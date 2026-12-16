#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
深圳电鸡模拟器 · 高细节电鸡 + 骑手 3D 资产（自制程序化几何，零外部素材）。

输出
    game/Assets/Models/EbikeDetail/*.obj      引擎 ModelImporter 真实导入的部件
    game/Assets/Models/EbikeDetail/manifest.json
    game/Tools/Art/manifest.json              同一份清单的工程侧副本
    game/Assets/Textures/M0Art/sign_*.png     无品牌通用店招贴图（自制文字排版）

坐标约定（M0 游戏世界行驶方向）
    单位米；原点在底部中心（地面 y=0）；+Z 为车头方向；+X 为右；+Y 为上。
    这与 M0 的行驶方向一致，挂进玩家/AI 根节点不需要再转 180°。

用法
    python game/Tools/Art/generate_art_assets.py
"""

import json
import math
import os

# ---------------------------------------------------------------------------
# 尺寸
# ---------------------------------------------------------------------------
WHEEL_R = 0.238
TIRE_TUBE_R = 0.034
RIM_R = 0.172
AXLE_Y = WHEEL_R
FRONT_Z = 0.600
REAR_Z = -0.600

# 材质键（与 EbikeDetailPipeline.cs 的 MatSpecs 一一对应）
MAT_BODY = "Body"
MAT_DARK = "Dark"
MAT_METAL = "Metal"
MAT_TIRE = "Tire"
MAT_LIGHT_F = "LightFront"
MAT_LIGHT_R = "LightRear"
MAT_SHIRT = "Shirt"
MAT_PANTS = "Pants"
MAT_SKIN = "Skin"
MAT_HELMET = "Helmet"


class Prim:
    def __init__(self, verts, norms, uvs, faces):
        self.verts = verts
        self.norms = norms
        self.uvs = uvs
        self.faces = faces


def _norm(v):
    x, y, z = v
    m = math.sqrt(x * x + y * y + z * z)
    return (0.0, 0.0, 0.0) if m < 1e-9 else (x / m, y / m, z / m)


def _rot_x(v, deg, pivot=(0.0, 0.0, 0.0)):
    a = math.radians(deg)
    c, s = math.cos(a), math.sin(a)
    x, y, z = v[0] - pivot[0], v[1] - pivot[1], v[2] - pivot[2]
    return (pivot[0] + x, pivot[1] + y * c - z * s, pivot[2] + y * s + z * c)


def _rot_z(v, deg, pivot=(0.0, 0.0, 0.0)):
    a = math.radians(deg)
    c, s = math.cos(a), math.sin(a)
    x, y, z = v[0] - pivot[0], v[1] - pivot[1], v[2] - pivot[2]
    return (pivot[0] + x * c - y * s, pivot[1] + x * s + y * c, pivot[2] + z)


def _rot_y(v, deg, pivot=(0.0, 0.0, 0.0)):
    a = math.radians(deg)
    c, s = math.cos(a), math.sin(a)
    x, y, z = v[0] - pivot[0], v[1] - pivot[1], v[2] - pivot[2]
    return (pivot[0] + x * c + z * s, pivot[1] + y, pivot[2] - x * s + z * c)


def box(cx, cy, cz, sx, sy, sz, taper=1.0, rot_x=0.0, rot_z=0.0):
    hb_x, hb_z = sx / 2.0, sz / 2.0
    ht_x, ht_z = hb_x * taper, hb_z * taper
    y0, y1 = cy - sy / 2.0, cy + sy / 2.0
    b = [(cx - hb_x, y0, cz - hb_z), (cx + hb_x, y0, cz - hb_z),
         (cx + hb_x, y0, cz + hb_z), (cx - hb_x, y0, cz + hb_z)]
    t = [(cx - ht_x, y1, cz - ht_z), (cx + ht_x, y1, cz - ht_z),
         (cx + ht_x, y1, cz + ht_z), (cx - ht_x, y1, cz + ht_z)]
    quads = [(0, 1, 2, 3), (4, 7, 6, 5), (0, 4, 5, 1), (1, 5, 6, 2), (2, 6, 7, 3), (3, 7, 4, 0)]
    uv_local = [(0, 0), (1, 0), (1, 1), (0, 1)]
    verts, norms, uvs, faces = [], [], [], []
    for q in quads:
        p = [(b if idx < 4 else t)[idx if idx < 4 else idx - 4] for idx in q]
        e1 = (p[1][0] - p[0][0], p[1][1] - p[0][1], p[1][2] - p[0][2])
        e2 = (p[2][0] - p[0][0], p[2][1] - p[0][1], p[2][2] - p[0][2])
        n = _norm((e1[1] * e2[2] - e1[2] * e2[1],
                   e1[2] * e2[0] - e1[0] * e2[2],
                   e1[0] * e2[1] - e1[1] * e2[0]))
        if rot_x or rot_z:
            n = _norm(_rot_x(_rot_z(n, rot_z), rot_x))
        base = len(verts)
        for k in range(4):
            pv = p[k]
            if rot_x or rot_z:
                pv = _rot_x(_rot_z(pv, rot_z, (cx, cy, cz)), rot_x, (cx, cy, cz))
            verts.append(pv)
            norms.append(n)
            uvs.append(uv_local[k])
        faces.append((base, base + 1, base + 2, base + 3))
    return Prim(verts, norms, uvs, faces)


def cylinder(p0, p1, r0, seg=14, caps=True, r1=None):
    """任意方向圆台（r0 在 p0，r1 在 p1）。"""
    if r1 is None:
        r1 = r0
    ax = (p1[0] - p0[0], p1[1] - p0[1], p1[2] - p0[2])
    length = math.sqrt(sum(c * c for c in ax))
    if length < 1e-9:
        return Prim([], [], [], [])
    ax = _norm(ax)
    helper = (0.0, 1.0, 0.0) if abs(ax[1]) < 0.9 else (1.0, 0.0, 0.0)
    u = _norm((ax[1] * helper[2] - ax[2] * helper[1],
               ax[2] * helper[0] - ax[0] * helper[2],
               ax[0] * helper[1] - ax[1] * helper[0]))
    v = (ax[1] * u[2] - ax[2] * u[1],
         ax[2] * u[0] - ax[0] * u[2],
         ax[0] * u[1] - ax[1] * u[0])
    verts, norms, uvs, faces = [], [], [], []
    slope = (r0 - r1) / length
    for end, (p, r) in enumerate(((p0, r0), (p1, r1))):
        for i in range(seg):
            a = 2 * math.pi * i / seg
            d = (u[0] * math.cos(a) + v[0] * math.sin(a),
                 u[1] * math.cos(a) + v[1] * math.sin(a),
                 u[2] * math.cos(a) + v[2] * math.sin(a))
            n = _norm((d[0] + ax[0] * slope, d[1] + ax[1] * slope, d[2] + ax[2] * slope))
            verts.append((p[0] + r * d[0], p[1] + r * d[1], p[2] + r * d[2]))
            norms.append(n)
            uvs.append((i / seg, 0.0 if end == 0 else 1.0))
    for i in range(seg):
        j = (i + 1) % seg
        faces.append((i, j, seg + j, seg + i))
    if caps:
        for idx, (endp, r) in enumerate(((p0, r0), (p1, r1))):
            if r <= 1e-6:
                continue
            nb = _norm(tuple(-ax[k] if idx == 0 else ax[k] for k in range(3)))
            center = len(verts)
            verts.append(endp)
            norms.append(nb)
            uvs.append((0.5, 0.5))
            ring = list(range(seg)) if idx == 0 else list(range(seg, 2 * seg))
            for k in range(seg):
                i1, i2 = ring[k], ring[(k + 1) % seg]
                faces.append((center, i2, i1) if idx == 0 else (center, i1, i2))
    return Prim(verts, norms, uvs, faces)


def torus(cx, cy, cz, R, r, th0, th1, seg=36, tube_seg=10):
    """绕 X 轴的圆环（环面在 YZ 平面）。theta=0 指向 +Y，+90° 指向 +Z（车头）。"""
    verts, norms, uvs, faces = [], [], [], []
    span = th1 - th0
    closed = abs(span - 2 * math.pi) < 1e-6
    rings = seg + 1 if not closed else seg
    for i in range(rings):
        th = th0 + span * i / seg
        rd = (0.0, math.cos(th), math.sin(th))
        cl = (cx, cy + R * rd[1], cz + R * rd[2])
        for j in range(tube_seg):
            ph = 2 * math.pi * j / tube_seg
            n = (math.sin(ph), rd[1] * math.cos(ph), rd[2] * math.cos(ph))
            verts.append((cl[0] + r * n[0], cl[1] + r * n[1], cl[2] + r * n[2]))
            norms.append(_norm(n))
            uvs.append((i / seg, j / tube_seg))
    ring_count = rings if closed else rings - 1
    for i in range(ring_count):
        i2 = (i + 1) % rings
        for j in range(tube_seg):
            j2 = (j + 1) % tube_seg
            a = i * tube_seg + j
            b = i * tube_seg + j2
            c = i2 * tube_seg + j2
            d = i2 * tube_seg + j
            faces.append((a, b, c, d))
    if not closed:
        # 两端补圆心小扇面，避免劈开的管口发黑
        for idx, th in ((0, th0), (1, th1)):
            rd = (0.0, math.cos(th), math.sin(th))
            cl = (cx, cy + R * rd[1], cz + R * rd[2])
            center = len(verts)
            verts.append(cl)
            tangent = (0.0, -math.sin(th), math.cos(th))
            norm_dir = _norm(tuple(-tangent[k] if idx == 0 else tangent[k] for k in range(3)))
            norms.append(norm_dir)
            uvs.append((0.5, 0.5))
            base = idx * seg * tube_seg if not closed else 0
            for j in range(tube_seg):
                j2 = (j + 1) % tube_seg
                faces.append((center, base + j, base + j2))
    return Prim(verts, norms, uvs, faces)


def ellipsoid(cx, cy, cz, rx, ry, rz, seg=16, rings=10, rot_x=0.0, rot_z=0.0):
    verts, norms, uvs, faces = [], [], [], []
    # 顶点：从上极到下极，中间 rings-1 圈
    verts.append((cx, cy + ry, cz))
    norms.append(_norm((0.0, 1.0, 0.0)))
    uvs.append((0.5, 1.0))
    for r in range(1, rings):
        phi = math.pi * r / rings
        sp, cp = math.sin(phi), math.cos(phi)
        for s in range(seg):
            th = 2 * math.pi * s / seg
            x = rx * sp * math.cos(th)
            y = ry * cp
            z = rz * sp * math.sin(th)
            n = _norm((x / (rx * rx), y / (ry * ry), z / (rz * rz)))
            p = (cx + x, cy + y, cz + z)
            if rot_x or rot_z:
                p = _rot_x(_rot_z(p, rot_z, (cx, cy, cz)), rot_x, (cx, cy, cz))
                n = _norm(_rot_x(_rot_z(n, rot_z), rot_x))
            verts.append(p)
            norms.append(n)
            uvs.append((s / seg, 1.0 - r / rings))
    bottom = len(verts)
    verts.append((cx, cy - ry, cz))
    norms.append(_norm((0.0, -1.0, 0.0)))
    uvs.append((0.5, 0.0))
    # 顶帽
    for s in range(seg):
        s2 = (s + 1) % seg
        faces.append((0, 1 + s2, 1 + s))
    # 中间带
    for r in range(0, rings - 2):
        base_a = 1 + r * seg
        base_b = 1 + (r + 1) * seg
        for s in range(seg):
            s2 = (s + 1) % seg
            faces.append((base_a + s, base_a + s2, base_b + s2, base_b + s))
    # 底帽
    base_last = 1 + (rings - 2) * seg
    for s in range(seg):
        s2 = (s + 1) % seg
        faces.append((base_last + s, base_last + s2, bottom))
    # 旋转法线已在上面处理；顶点绕序交给写盘前统一按法线翻转
    return Prim(verts, norms, uvs, faces)


def loft(sections, seg=16, cap=True):
    """沿 Z 轴放样的椭圆截面平滑壳体。sections: [(z, cy, rx, ry), ...] 从后往前。"""
    n = len(sections)
    verts, norms, uvs, faces = [], [], [], []
    for i, (z, cy, rx, ry) in enumerate(sections):
        # 前后截面差分算轴向斜率
        i0 = max(0, i - 1)
        i1 = min(n - 1, i + 1)
        dz = sections[i1][0] - sections[i0][0]
        if abs(dz) < 1e-6:
            dz = 1e-3
        drx = (sections[i1][2] - sections[i0][2]) / dz
        dry = (sections[i1][3] - sections[i0][3]) / dz
        dcy = (sections[i1][1] - sections[i0][1]) / dz
        for s in range(seg):
            th = 2 * math.pi * s / seg
            ct, st = math.cos(th), math.sin(th)
            x = rx * ct
            y = cy + ry * st
            verts.append((x, y, z))
            # 外法线近似：径向 (ct/rx, st/ry, 0) 减去切向斜率贡献
            nx = ct / max(rx, 1e-4)
            ny = st / max(ry, 1e-4)
            nz = -(nx * (drx * ct) + ny * (dcy + dry * st)) / max(1.0, abs(drx) + abs(dry) + abs(dcy))
            norms.append(_norm((nx, ny, nz)))
            uvs.append((s / seg, i / max(1, n - 1)))
    for i in range(n - 1):
        for s in range(seg):
            s2 = (s + 1) % seg
            a, b = i * seg + s, i * seg + s2
            c, d = (i + 1) * seg + s2, (i + 1) * seg + s
            faces.append((a, b, c, d))
    if cap:
        for end, idx in ((sections[0], 0), (sections[-1], 1)):
            z, cy, rx, ry = end
            center = len(verts)
            verts.append((0.0, cy, z))
            norms.append((0.0, 0.0, -1.0 if idx == 0 else 1.0))
            uvs.append((0.5, 0.5))
            base = idx * (n - 1) * seg
            for s in range(seg):
                s2 = (s + 1) % seg
                faces.append((center, base + s2, base + s) if idx == 0 else (center, base + s, base + s2))
    return Prim(verts, norms, uvs, faces)


def merge(prims):
    verts, norms, uvs, faces = [], [], [], []
    for p in prims:
        base = len(verts)
        verts.extend(p.verts)
        norms.extend(p.norms)
        uvs.extend(p.uvs)
        for f in p.faces:
            faces.append(tuple(i + base for i in f))
    return Prim(verts, norms, uvs, faces)


# ---------------------------------------------------------------------------
# 部件装配
# ---------------------------------------------------------------------------
def build_parts():
    parts = {}

    def add(name, material, prims):
        parts[name] = {"material": material, "prims": prims}

    # ---------------- 车身（挂 Bone_Body） ----------------
    body = []
    # 后部座桶/电池仓：平滑放样
    body.append(loft([
        (-0.780, 0.605, 0.030, 0.028),
        (-0.740, 0.625, 0.068, 0.055),
        (-0.640, 0.630, 0.105, 0.085),
        (-0.440, 0.615, 0.130, 0.112),
        (-0.180, 0.590, 0.140, 0.125),
        (0.060, 0.535, 0.136, 0.118),
        (0.180, 0.480, 0.122, 0.105),
        (0.230, 0.430, 0.100, 0.085),
    ], seg=18))
    # 前围板（腿挡）：收窄的直立椭圆面板 + 上缘头罩
    body.append(ellipsoid(0.0, 0.665, 0.475, 0.145, 0.245, 0.052, seg=18, rings=12, rot_x=-4.0))
    body.append(ellipsoid(0.0, 0.895, 0.512, 0.100, 0.070, 0.068, seg=16, rings=10, rot_x=8.0))
    # 两侧脚踏侧裙（车色）
    for sx in (-1.0, 1.0):
        body.append(box(sx * 0.130, 0.335, 0.070, 0.030, 0.070, 0.440, taper=0.85))
    # 后挡泥板弧（罩住后轮上半）
    body.append(torus(0.0, AXLE_Y, REAR_Z, 0.256, 0.024, math.radians(-125), math.radians(38), 26, 8))
    # 前挡泥板弧（挂转向组也在转向部件里加一份；这里只做后部）
    # 座垫（黑色）
    seat = loft([
        (-0.420, 0.790, 0.105, 0.038),
        (-0.340, 0.804, 0.140, 0.052),
        (-0.160, 0.810, 0.148, 0.054),
        (0.020, 0.792, 0.132, 0.046),
        (0.120, 0.765, 0.092, 0.034),
    ], seg=14)
    # 座桶后部小靠背
    add("EB_Body", MAT_BODY, body)
    add("EB_Seat", MAT_DARK, [seat])

    # ---------------- 黑色/橡胶/塑料件 ----------------
    dark = []
    # 内侧腿挡软垫 + 脚踏垫
    dark.append(box(0.0, 0.620, 0.402, 0.235, 0.360, 0.028, taper=0.90, rot_x=-4.0))
    dark.append(box(0.0, 0.316, 0.075, 0.245, 0.030, 0.430))
    # 脚踏板边框
    for sx in (-0.134, 0.134):
        dark.append(box(sx, 0.335, 0.075, 0.018, 0.025, 0.445))
    # 后扶手/尾翼黑色小件
    dark.append(box(0.0, 0.805, -0.505, 0.235, 0.028, 0.050, taper=0.85))
    # 尾灯座
    dark.append(box(0.0, 0.655, -0.755, 0.135, 0.075, 0.045, taper=0.82))
    # 牌照框（后牌，深色边框）
    dark.append(box(0.0, 0.565, -0.786, 0.198, 0.122, 0.016))
    # 后挡泥板支撑
    for sx in (-0.070, 0.070):
        dark.append(cylinder((sx, 0.42, -0.60), (sx, 0.71, -0.745), 0.013, 8))
    # 后平叉
    for sx in (-0.095, 0.095):
        dark.append(box(sx, 0.295, -0.36, 0.036, 0.060, 0.50, taper=0.8))
    add("EB_Dark", MAT_DARK, dark)

    # ---------------- 金属件（车架、货架、撑脚） ----------------
    metal = []
    # 后货架框架
    for sx in (-0.145, 0.145):
        metal.append(cylinder((sx, 0.815, -0.82), (sx, 0.840, -0.40), 0.012, 8))
    for zz in (-0.80, -0.68, -0.55, -0.43):
        metal.append(cylinder((-0.145, 0.825, zz), (0.145, 0.825, zz), 0.010, 8))
    # 货架支撑斜杆
    for sx in (-0.135, 0.135):
        metal.append(cylinder((sx, 0.82, -0.76), (sx, 0.50, -0.58), 0.011, 8))
    # 主车架下管（藏在车身下，露出一点机械感）
    metal.append(cylinder((0.0, 0.32, 0.38), (0.0, 0.32, -0.42), 0.024, 10))
    # 驻车撑脚（收起状态）
    metal.append(cylinder((-0.135, 0.30, -0.12), (-0.185, 0.20, -0.42), 0.012, 8))
    metal.append(box(-0.19, 0.19, -0.45, 0.04, 0.015, 0.12))
    # 后轮轴 / 轮毂螺母
    metal.append(cylinder((-0.075, AXLE_Y, REAR_Z), (0.075, AXLE_Y, REAR_Z), 0.025, 10))
    # 尾灯罩装饰条
    metal.append(box(0.0, 0.690, -0.752, 0.145, 0.012, 0.050))
    # 后牌照板（铝板）
    metal.append(box(0.0, 0.565, -0.798, 0.166, 0.092, 0.008))
    add("EB_Metal", MAT_METAL, metal)

    # ---------------- 尾灯 ----------------
    add("EB_LightRear", MAT_LIGHT_R, [
        box(0.0, 0.648, -0.778, 0.095, 0.042, 0.016),
    ])

    # ---------------- 转向组（挂 Bone_Steer） ----------------
    steer_metal = []
    steer_dark = []
    steer_body = []
    steer_light = []
    # 前叉两根 + 前叉肩
    for sx in (-0.092, 0.092):
        steer_metal.append(cylinder((sx, 0.705, 0.535), (sx, AXLE_Y, FRONT_Z), 0.019, 10))
        steer_metal.append(cylinder((sx, 0.68, 0.535), (sx, 0.55, 0.555), 0.024, 10))  # 防尘套
    steer_metal.append(box(0.0, 0.715, 0.535, 0.235, 0.035, 0.060, rot_x=-6.0))
    # 把立 + 车把
    steer_metal.append(cylinder((0.0, 0.735, 0.535), (0.0, 0.985, 0.485), 0.024, 12))
    steer_metal.append(cylinder((0.0, 0.985, 0.485), (0.0, 0.998, 0.462), 0.030, 10))
    steer_metal.append(cylinder((-0.175, 0.998, 0.462), (0.175, 0.998, 0.462), 0.016, 12))
    # 车把两端（微后掠）
    for sx in (-1.0, 1.0):
        steer_metal.append(cylinder((sx * 0.175, 0.998, 0.462), (sx * 0.285, 0.992, 0.435), 0.014, 10))
        # 刹车牛角
        steer_metal.append(cylinder((sx * 0.205, 1.005, 0.470), (sx * 0.275, 0.990, 0.490), 0.006, 6))
        # 后视镜杆 + 镜壳
        steer_metal.append(cylinder((sx * 0.185, 1.015, 0.468), (sx * 0.245, 1.165, 0.420), 0.007, 8))
        steer_dark.append(ellipsoid(sx * 0.252, 1.192, 0.412, 0.060, 0.044, 0.018, seg=12, rings=8, rot_x=-10.0, rot_z=sx * -10.0))
        # 握把
        steer_dark.append(cylinder((sx * 0.185, 0.996, 0.458), (sx * 0.292, 0.991, 0.432), 0.022, 12))
        # 转向灯小圆点
        steer_light.append(box(sx * 0.150, 0.895, 0.558, 0.028, 0.018, 0.014))
    # 仪表盘 + 小屏
    steer_dark.append(box(0.0, 1.035, 0.485, 0.165, 0.070, 0.070, taper=0.82, rot_x=-20.0))
    steer_light.append(box(0.0, 1.054, 0.514, 0.105, 0.042, 0.012, rot_x=-20.0))
    # 前大灯：壳体 + 横向透镜（APR 前脸）
    steer_dark.append(ellipsoid(0.0, 0.845, 0.542, 0.105, 0.062, 0.040, seg=14, rings=8))
    steer_light.append(ellipsoid(0.0, 0.845, 0.566, 0.085, 0.036, 0.020, seg=14, rings=8))
    # 前挡泥板（车色）
    steer_body.append(torus(0.0, AXLE_Y, FRONT_Z, 0.256, 0.022, math.radians(24), math.radians(148), 26, 8))
    # 前轮轴
    steer_metal.append(cylinder((-0.075, AXLE_Y, FRONT_Z), (0.075, AXLE_Y, FRONT_Z), 0.025, 10))
    add("EB_Steer_Metal", MAT_METAL, steer_metal)
    add("EB_Steer_Dark", MAT_DARK, steer_dark)
    add("EB_Steer_Body", MAT_BODY, steer_body)
    add("EB_Steer_Light", MAT_LIGHT_F, steer_light)

    # ---------------- 车轮 ----------------
    for tag, z in (("F", FRONT_Z), ("R", REAR_Z)):
        tire = [torus(0.0, AXLE_Y, z, WHEEL_R - TIRE_TUBE_R, TIRE_TUBE_R, 0.0, 2 * math.pi, 36, 12)]
        # 胎面中间一条细排水槽（略缩小的窄环）
        tire.append(torus(0.0, AXLE_Y, z, WHEEL_R - 0.004, 0.010, 0.0, 2 * math.pi, 36, 6))
        add("EB_Tire_" + tag, MAT_TIRE, tire)

        rim = [torus(0.0, AXLE_Y, z, RIM_R, 0.012, 0.0, 2 * math.pi, 30, 8)]
        rim.append(cylinder((-0.040, AXLE_Y, z), (0.040, AXLE_Y, z), 0.038, 12))
        for k in range(6):
            a = 2 * math.pi * k / 6 + 0.20
            p0 = (0.0, AXLE_Y + 0.030 * math.cos(a), z + 0.030 * math.sin(a))
            p1 = (0.0, AXLE_Y + (RIM_R - 0.010) * math.cos(a), z + (RIM_R - 0.010) * math.sin(a))
            rim.append(cylinder(p0, p1, 0.007, 6, caps=False))
        # 刹车盘
        rim.append(cylinder((0.034, AXLE_Y, z), (0.040, AXLE_Y, z), 0.095, 20))
        add("EB_Rim_" + tag, MAT_METAL, rim)

    # ---------------- 骑手（挂 Bone_Rider / Bone_Head） ----------------
    # 上衣：躯干 + 肩 + 双臂袖子 + 领口
    shirt = []
    shirt.append(ellipsoid(0.0, 1.170, -0.135, 0.172, 0.245, 0.108, seg=18, rings=12, rot_x=11.0))
    shirt.append(ellipsoid(0.0, 1.350, -0.070, 0.205, 0.070, 0.094, seg=16, rings=10, rot_x=8.0))
    # 衣摆
    shirt.append(ellipsoid(0.0, 0.985, -0.160, 0.162, 0.070, 0.105, seg=16, rings=8))
    # 肩到肘到腕：袖子
    for sx in (-1.0, 1.0):
        shoulder = (sx * 0.188, 1.340, -0.055)
        elbow = (sx * 0.228, 1.120, 0.035)
        wrist = (sx * 0.235, 0.998, 0.415)
        shirt.append(ellipsoid(sx * 0.188, 1.336, -0.055, 0.058, 0.062, 0.060, seg=12, rings=8))
        shirt.append(cylinder(shoulder, elbow, 0.056, 12, r1=0.047))
        shirt.append(ellipsoid(elbow[0], elbow[1], elbow[2], 0.050, 0.050, 0.050, seg=12, rings=8))
        shirt.append(cylinder(elbow, wrist, 0.046, 12, r1=0.036))
    add("Rider_Shirt", MAT_SHIRT, shirt)

    # 裤子：骨盆 + 双腿 + 鞋（鞋用 Dark 材质单独放）
    pants = []
    pants.append(ellipsoid(0.0, 0.945, -0.165, 0.158, 0.100, 0.118, seg=16, rings=10))
    for sx in (-1.0, 1.0):
        hip = (sx * 0.095, 0.935, -0.140)
        knee = (sx * 0.132, 0.725, 0.075)
        ankle = (sx * 0.138, 0.395, 0.070)
        pants.append(ellipsoid(hip[0], hip[1], hip[2], 0.086, 0.085, 0.085, seg=12, rings=8))
        pants.append(cylinder(hip, knee, 0.079, 12, r1=0.063))
        pants.append(ellipsoid(knee[0], knee[1], knee[2], 0.065, 0.062, 0.066, seg=12, rings=8))
        pants.append(cylinder(knee, ankle, 0.060, 12, r1=0.044))
        # 裤脚盖住脚踝
        pants.append(cylinder((ankle[0], ankle[1] + 0.04, ankle[2]), (ankle[0], ankle[1] - 0.02, ankle[2] + 0.01), 0.049, 12, r1=0.050))
    add("Rider_Pants", MAT_PANTS, pants)

    # 深色：鞋 + 手套 + 腰带
    rd = []
    for sx in (-1.0, 1.0):
        rd.append(ellipsoid(sx * 0.138, 0.325, 0.125, 0.052, 0.042, 0.112, seg=12, rings=8))
        rd.append(ellipsoid(sx * 0.138, 0.345, 0.050, 0.048, 0.040, 0.060, seg=10, rings=6))
        # 手套握把
        rd.append(ellipsoid(sx * 0.238, 0.998, 0.432, 0.040, 0.040, 0.052, seg=12, rings=8))
        # 鞋底
        rd.append(box(sx * 0.138, 0.292, 0.125, 0.095, 0.018, 0.215, taper=0.9))
    rd.append(ellipsoid(0.0, 0.985, -0.160, 0.165, 0.025, 0.108, seg=16, rings=4))  # 腰带
    # 眼睛（半盔下露出的面部）
    for sx in (-1.0, 1.0):
        rd.append(ellipsoid(sx * 0.032, 1.578, 0.064, 0.011, 0.007, 0.008, seg=8, rings=6))
    add("Rider_Dark", MAT_DARK, rd)

    # 皮肤：脖子 + 头 + 耳朵 + 鼻子 + 手背露出一点
    skin = []
    skin.append(cylinder((0.0, 1.405, -0.060), (0.0, 1.500, -0.035), 0.050, 12))
    skin.append(ellipsoid(0.0, 1.555, -0.025, 0.086, 0.108, 0.096, seg=16, rings=12))
    for sx in (-1.0, 1.0):
        skin.append(ellipsoid(sx * 0.086, 1.552, -0.028, 0.017, 0.030, 0.022, seg=8, rings=6))
    skin.append(ellipsoid(0.0, 1.545, 0.064, 0.020, 0.028, 0.026, seg=10, rings=6))
    add("Rider_Skin", MAT_SKIN, skin)

    # 头盔：壳体 + 后扰流 + 帽檐 + 顶部/后部通风槽
    helmet = []
    # 半盔：上移后移，露出面部；保留后扰流、短帽檐与护耳片
    helmet.append(ellipsoid(0.0, 1.620, -0.055, 0.120, 0.120, 0.126, seg=18, rings=12, rot_x=-5.0))
    helmet.append(ellipsoid(0.0, 1.585, -0.150, 0.092, 0.060, 0.048, seg=14, rings=8))
    # 帽檐（短檐，位于前额上方）
    helmet.append(box(0.0, 1.656, 0.070, 0.190, 0.020, 0.076, taper=0.88, rot_x=-18.0))
    # 左右护耳片（浅灰塑料）
    for sx in (-1.0, 1.0):
        helmet.append(ellipsoid(sx * 0.110, 1.578, -0.045, 0.020, 0.050, 0.044, seg=10, rings=8))
    # 黑色通风口/饰条（Helmet 材质里做暗色不行，另放 Rider_Dark）
    add("Rider_Helmet", MAT_HELMET, helmet)

    helmet_trim = []
    # 后脑横向饰条 + 顶部两条通风槽 + 下巴系带
    helmet_trim.append(box(0.0, 1.615, -0.172, 0.110, 0.016, 0.018, rot_x=-8.0))
    for sx in (-0.040, 0.040):
        helmet_trim.append(box(sx, 1.704, -0.060, 0.026, 0.010, 0.125, rot_x=-12.0))
    for sx in (-1.0, 1.0):
        helmet_trim.append(cylinder((sx * 0.106, 1.575, -0.028), (sx * 0.060, 1.438, 0.000), 0.007, 6))
    # 前额黑色护目镜条（帽檐上方）
    helmet_trim.append(box(0.0, 1.648, 0.058, 0.168, 0.022, 0.026, taper=0.92, rot_x=-16.0))
    # 后部小沿
    helmet_trim.append(box(0.0, 1.535, -0.163, 0.140, 0.018, 0.055, taper=0.85))
    add("Rider_HelmetTrim", MAT_DARK, helmet_trim)

    # 外卖箱：几何完整的一体箱（默认隐藏，场景生成器按变体启用）
    dbox = []
    dbox.append(box(0.0, 1.065, -0.640, 0.430, 0.430, 0.400, taper=0.94))
    dbox.append(box(0.0, 1.292, -0.640, 0.455, 0.040, 0.425, taper=0.98))
    dbox.append(box(0.0, 1.315, -0.640, 0.380, 0.015, 0.350))  # 顶盖凹槽/提手
    # 箱体侧面压条（同色）
    for sx in (-1.0, 1.0):
        dbox.append(box(sx * 0.218, 1.065, -0.640, 0.010, 0.360, 0.050))
    # 底部托架
    dbox.append(box(0.0, 0.842, -0.640, 0.400, 0.025, 0.370))
    add("Delivery_Box", MAT_SHIRT, dbox)

    return parts


# ---------------------------------------------------------------------------
# OBJ 输出
# ---------------------------------------------------------------------------
def write_obj(path, part):
    prims = part["prims"]
    grid = 4
    cell_w = 1.0 / grid
    verts, norms, uvs, faces = [], [], [], []
    for pi, pr in enumerate(prims):
        if not pr.verts:
            continue
        gx, gy = pi % grid, pi // grid
        base = len(verts)
        verts.extend(pr.verts)
        norms.extend(pr.norms)
        for (uu, vv) in pr.uvs:
            uvs.append((gx * cell_w + uu * cell_w, gy * cell_w + vv * cell_w))
        for f in pr.faces:
            faces.append(tuple(i + base for i in f))
    # 绕序自检：按顶点法线和几何法线方向修正每个面
    flipped = 0
    for fi, f in enumerate(faces):
        p0, p1, p2 = verts[f[0]], verts[f[1]], verts[f[2]]
        e1 = (p1[0] - p0[0], p1[1] - p0[1], p1[2] - p0[2])
        e2 = (p2[0] - p0[0], p2[1] - p0[1], p2[2] - p0[2])
        g = (e1[1] * e2[2] - e1[2] * e2[1], e1[2] * e2[0] - e1[0] * e2[2],
             e1[0] * e2[1] - e1[1] * e2[0])
        av = (0.0, 0.0, 0.0)
        for idx in f:
            av = (av[0] + norms[idx][0], av[1] + norms[idx][1], av[2] + norms[idx][2])
        if g[0] * av[0] + g[1] * av[1] + g[2] * av[2] < 0:
            faces[fi] = tuple(reversed(f))
            flipped += 1
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        f.write("# 深圳电鸡模拟器 · 精细电鸡与骑手 · 程序化生成（自制，可商用）\n")
        f.write("# 生成器: game/Tools/Art/generate_art_assets.py\n")
        f.write("# 单位: 米；原点在底部中心；朝向 +Z（M0 行驶方向），+X 为右\n")
        f.write("o %s\n" % os.path.splitext(os.path.basename(path))[0])
        for v in verts:
            f.write("v %.5f %.5f %.5f\n" % v)
        for t in uvs:
            f.write("vt %.5f %.5f\n" % t)
        for n in norms:
            f.write("vn %.5f %.5f %.5f\n" % n)
        for fa in faces:
            f.write("f " + " ".join("%d/%d/%d" % (i + 1, i + 1, i + 1) for i in fa) + "\n")
    xs = [v[0] for v in verts]
    ys = [v[1] for v in verts]
    zs = [v[2] for v in verts]
    return {
        "vertices": len(verts),
        "faces": len(faces),
        "triangles": sum(len(f) - 2 for f in faces),
        "flipped_faces_repaired": flipped,
        "bbox_min": [round(min(xs), 4), round(min(ys), 4), round(min(zs), 4)] if verts else [0, 0, 0],
        "bbox_max": [round(max(xs), 4), round(max(ys), 4), round(max(zs), 4)] if verts else [0, 0, 0],
    }


# ---------------------------------------------------------------------------
# 无品牌通用店招贴图（PIL 可用时生成；不影响 OBJ 输出）
# ---------------------------------------------------------------------------
def generate_signs(out_dir):
    try:
        from PIL import Image, ImageDraw, ImageFont
    except Exception as e:  # pragma: no cover
        print("PIL 不可用，跳过店招贴图:", e)
        return []
    os.makedirs(out_dir, exist_ok=True)
    font_path = r"E:\sz-ebike-build\NotoSansSC-Regular.full.otf"
    if not os.path.exists(font_path):
        font_path = os.path.join(os.path.dirname(os.path.dirname(os.path.dirname(os.path.dirname(out_dir)))), "UI设计", "字体", "SZDQDisplay-Regular.otf")
    specs = [
        ("sign_food.png", "肠粉 · 生榨粉 · 夜宵", (168, 26, 22), (255, 226, 150)),
        ("sign_tea.png", "奶茶 · 柠檬茶 · 糖水", (14, 96, 108), (235, 250, 245)),
        ("sign_service.png", "修车 · 换电 · 便利店", (22, 42, 88), (255, 214, 120)),
        ("sign_notice.png", "前方施工  减速慢行", (18, 58, 118), (255, 255, 255)),
    ]
    written = []
    for fn, text, bg, fg in specs:
        w, h = 768, 192
        img = Image.new("RGB", (w, h), bg)
        d = ImageDraw.Draw(img)
        # 外框和内描边
        d.rectangle([6, 6, w - 7, h - 7], outline=fg, width=4)
        d.rectangle([14, 14, w - 15, h - 15], outline=tuple(int(c * 0.65 + b * 0.35) for c, b in zip(bg, fg)), width=2)
        font = None
        for size in (72, 64, 56, 48):
            try:
                font = ImageFont.truetype(font_path, size)
                break
            except Exception:
                font = None
        if font is None:
            font = ImageFont.load_default()
        tb = d.textbbox((0, 0), text, font=font)
        tw, th = tb[2] - tb[0], tb[3] - tb[1]
        d.text(((w - tw) / 2 - tb[0], (h - th) / 2 - tb[1] - 2), text, font=font, fill=fg)
        # 两侧小圆点装饰
        for cx in (44, w - 44):
            d.ellipse([cx - 12, h // 2 - 12, cx + 12, h // 2 + 12], fill=fg)
        path = os.path.join(out_dir, fn)
        img.save(path)
        written.append(fn)

    # ---------------- 立面贴图：混凝土 / 橱窗 / 卷闸 / 上层窗灯 / 远景天际线 ----------------
    import random
    import numpy as np
    from PIL import ImageFilter
    rnd = random.Random(20261217)

    def vgrad(w, h, stops):
        ys = np.linspace(0.0, 1.0, h)
        arr = np.zeros((h, w, 3), dtype=np.float32)
        for i in range(h):
            t = ys[i]
            for k in range(len(stops) - 1):
                t0, c0 = stops[k]
                t1, c1 = stops[k + 1]
                if t0 <= t <= t1:
                    f = 0.0 if t1 == t0 else (t - t0) / (t1 - t0)
                    arr[i, :, :] = [c0[j] * (1 - f) + c1[j] * f for j in range(3)]
                    break
        return arr

    def grain(arr, amp, rnd):
        h, w, _ = arr.shape
        n = np.array([[rnd.uniform(-amp, amp) for _ in range(w)] for _ in range(h)], dtype=np.float32)
        return np.clip(arr + n[:, :, None], 0, 255)

    # 中性灰混凝土（带分缝与雨渍，替换偏绿的 CC0 painted_concrete）
    arng = random.Random(20261218)
    cw, ch = 512, 512
    base = vgrad(cw, ch, [(0.0, (118, 122, 128)), (0.5, (132, 136, 142)), (1.0, (104, 108, 114))])
    # 低频云状明暗
    low = Image.fromarray(np.uint8(np.clip(grain(np.full((16, 16, 3), 128.0, dtype=np.float32), 26, arng), 0, 255)), "RGB").resize((cw, ch), Image.BILINEAR)
    low_arr = np.asarray(low, dtype=np.float32) - 128.0
    base = np.clip(base + low_arr * 0.45, 0, 255)
    base = grain(base, 8.0, arng)
    cimg = Image.fromarray(np.uint8(base), "RGB")
    cd = ImageDraw.Draw(cimg, "RGBA")
    # 立面分格缝：竖缝每 128px，层间缝每 170px
    for x in range(0, cw, 128):
        cd.line([(x, 0), (x, ch)], fill=(48, 52, 58, 150), width=3)
        cd.line([(x + 3, 0), (x + 3, ch)], fill=(180, 184, 190, 70), width=1)
    for y in range(60, ch, 170):
        cd.line([(0, y), (cw, y)], fill=(46, 50, 56, 140), width=3)
        cd.line([(0, y + 3), (cw, y + 3)], fill=(182, 186, 192, 64), width=1)
    # 雨水冲刷竖痕与底部泛碱
    for _ in range(26):
        x = arng.randrange(0, cw)
        wdt = arng.choice([2, 3, 4, 6])
        y0 = arng.randrange(0, 200)
        ln = arng.randrange(120, 360)
        cd.line([(x, y0), (x + arng.randint(-4, 4), min(ch, y0 + ln))], fill=(40, 44, 48, arng.randint(18, 46)), width=wdt)
    for x in range(0, cw, 128):
        cd.rectangle([x + 4, ch - 26, x + 124, ch - 2], fill=(196, 194, 184, 20))
    cimg.save(os.path.join(out_dir, "concrete_wall.png"))
    written.append("concrete_wall.png")

    def make_shop(fn, palette, style):
        w, h = 512, 256
        top, mid, bot = palette["top"], palette["mid"], palette["bot"]
        arr = vgrad(w, h, [(0.0, top), (0.34, mid), (1.0, bot)])
        arr = grain(arr, 5.0, arng)
        img = Image.fromarray(np.uint8(np.clip(arr, 0, 255)), "RGB")
        d = ImageDraw.Draw(img, "RGBA")
        # 天花与灯带
        d.rectangle([0, 0, w, 26], fill=(26, 22, 18, 255))
        for lx in (70, 196, 322, 448):
            d.rectangle([lx - 34, 8, lx + 34, 14], fill=palette["lamp"])
            d.ellipse([lx - 56, 2, lx + 56, 30], fill=palette["lamp_glow"])
        if style == "warm":
            # 后墙暖色灯箱菜单
            for i in range(3):
                mx = 168 + i * 62
                d.rectangle([mx, 38, mx + 50, 78], fill=(255, 220, 150, 235), outline=(120, 52, 26, 255), width=2)
                for ly in range(48, 74, 9):
                    d.line([(mx + 6, ly), (mx + 44, ly)], fill=(150, 62, 28, 220), width=2)
            # 两侧货架 + 商品
            for sx0, sx1 in ((18, 150), (362, 494)):
                d.rectangle([sx0, 92, sx1, 218], fill=(52, 34, 20, 255), outline=(24, 15, 10, 255), width=3)
                for row in range(4):
                    sy = 98 + row * 29
                    d.rectangle([sx0 + 4, sy + 22, sx1 - 4, sy + 25], fill=(120, 82, 46, 255))
                    px = sx0 + 8
                    while px < sx1 - 12:
                        bw = arng.choice([9, 11, 14])
                        bh = arng.choice([14, 17, 20])
                        col = arng.choice([(235, 86, 52), (248, 202, 88), (86, 148, 108), (232, 232, 214), (54, 100, 164)])
                        d.rectangle([px, sy + 22 - bh, px + bw, sy + 22], fill=col + (235,))
                        px += bw + arng.choice([2, 3, 5])
            # 中央收银台 / 关东煮柜
            d.rectangle([176, 168, 340, 236], fill=(58, 36, 22, 255), outline=(22, 14, 9, 255), width=3)
            d.rectangle([186, 156, 330, 172], fill=(255, 196, 108, 235))
            d.rectangle([254, 188, 286, 224], fill=(22, 18, 14, 235))
            d.rectangle([194, 118, 238, 160], fill=(236, 152, 62, 220))
        else:
            # 冷色便利店：背墙冰柜 + 货架
            for i in range(4):
                fx = 38 + i * 112
                d.rectangle([fx, 44, fx + 96, 204], fill=palette["fridge"], outline=(22, 42, 48, 255), width=4)
                d.rectangle([fx + 6, 52, fx + 90, 68], fill=(228, 248, 255, 240))
                for row in range(4):
                    sy = 76 + row * 30
                    d.rectangle([fx + 5, sy + 24, fx + 91, sy + 27], fill=(86, 126, 134, 255))
                    px = fx + 9
                    while px < fx + 84:
                        bw = arng.choice([8, 10, 12])
                        bh = arng.choice([13, 16, 19])
                        col = arng.choice([(72, 156, 190), (238, 244, 245), (232, 118, 72), (124, 196, 136), (246, 206, 96)])
                        d.rectangle([px, sy + 24 - bh, px + bw, sy + 24], fill=col + (230,))
                        px += bw + 3
                d.rectangle([fx + 42, 118, fx + 54, 190], fill=(52, 84, 92, 255))
            # 前景收银台
            d.rectangle([14, 190, 150, 240], fill=(40, 58, 64, 255), outline=(14, 26, 30, 255), width=3)
            d.rectangle([66, 152, 106, 190], fill=(24, 34, 40, 255))
            d.rectangle([72, 157, 100, 176], fill=(122, 224, 236, 230))
        # 玻璃反光斜带
        for rx in range(-40, w, 150):
            d.polygon([(rx, 0), (rx + 22, 0), (rx + 112, h), (rx + 84, h)], fill=(255, 255, 255, 16))
        # 边框竖梃与玻璃门框
        for fx0, fx1 in ((0, 12), (248, 262), (w - 12, w)):
            d.rectangle([fx0, 0, fx1, h], fill=(16, 17, 20, 255))
        d.line([(0, 242), (w, 242)], fill=(14, 14, 16, 255), width=5)
        img.save(os.path.join(out_dir, fn))
        written.append(fn)

    make_shop("shop_warm.png", {
        "top": (114, 68, 32), "mid": (242, 168, 92), "bot": (96, 54, 26),
        "lamp": (255, 236, 190), "lamp_glow": (255, 204, 120, 90), "fridge": (236, 176, 96),
    }, "warm")
    make_shop("shop_cool.png", {
        "top": (96, 130, 142), "mid": (176, 220, 230), "bot": (72, 96, 106),
        "lamp": (240, 252, 255), "lamp_glow": (180, 234, 255, 90), "fridge": (150, 204, 216),
    }, "cool")

    # 卷闸门（关闭档口，打破底商全亮的重复）
    shw, shh = 512, 256
    sh = vgrad(shw, shh, [(0.0, (92, 96, 102)), (0.45, (118, 122, 128)), (1.0, (66, 68, 74))])
    sh = grain(sh, 7.0, arng)
    simg = Image.fromarray(np.uint8(np.clip(sh, 0, 255)), "RGB")
    sd = ImageDraw.Draw(simg, "RGBA")
    for y in range(16, shh - 12, 10):
        sd.line([(0, y), (shw, y)], fill=(32, 34, 38, 165), width=3)
        sd.line([(0, y + 3), (shw, y + 3)], fill=(176, 180, 186, 58), width=1)
    sd.rectangle([0, 0, shw, 14], fill=(38, 40, 44, 255))
    sd.rectangle([0, shh - 14, shw, shh], fill=(28, 30, 34, 255))
    # 两张招租/告示贴纸
    sd.rectangle([64, 78, 168, 164], fill=(226, 210, 148, 235), outline=(70, 60, 36, 255), width=2)
    sd.rectangle([386, 96, 464, 152], fill=(96, 164, 168, 235), outline=(30, 62, 66, 255), width=2)
    for i in range(4):
        sd.line([(76, 96 + i * 14), (154, 96 + i * 14)], fill=(72, 62, 40, 220), width=3)
    for y in range(20, shh, 40):
        sd.line([(arng.randrange(40, 460), y), (arng.randrange(40, 460), y + 30)], fill=(30, 32, 36, 26), width=2)
    simg.save(os.path.join(out_dir, "shop_shutter.png"))
    written.append("shop_shutter.png")

    def make_window(fn, top, mid, bot, frame, blinds_col, tv=False):
        w, h = 192, 256
        arr = vgrad(w, h, [(0.0, top), (0.55, mid), (1.0, bot)])
        arr = grain(arr, 4.0, arng)
        wimg = Image.fromarray(np.uint8(np.clip(arr, 0, 255)), "RGB")
        wd = ImageDraw.Draw(wimg, "RGBA")
        # 百叶帘（上部 44%）
        wd.rectangle([12, 12, w - 12, int(h * 0.46)], fill=blinds_col + (232,))
        for y in range(16, int(h * 0.46), 9):
            wd.line([(13, y), (w - 13, y)], fill=(38, 34, 30, 110), width=2)
        # 窗帘 / 室内剪影
        wd.polygon([(12, 30), (54, 12), (46, h - 12), (12, h - 12)], fill=tuple(int(c * 0.62) for c in top) + (190,))
        wd.polygon([(w - 12, 50), (w - 56, 12), (w - 46, h - 12), (w - 12, h - 12)], fill=tuple(int(c * 0.58) for c in top) + (185,))
        if tv:
            wd.rectangle([70, 132, 132, 186], fill=(110, 170, 220, 190))
        else:
            wd.line([(72, 220), (72, 168)], fill=(24, 32, 24, 180), width=4)
            wd.ellipse([52, 140, 96, 176], fill=(34, 58, 38, 170))
        # 窗框十字与外框
        wd.rectangle([0, 0, w - 1, h - 1], outline=frame + (255,), width=12)
        wd.rectangle([w // 2 - 4, 8, w // 2 + 4, h - 8], fill=frame + (255,))
        wd.rectangle([8, int(h * 0.56) - 4, w - 8, int(h * 0.56) + 4], fill=frame + (255,))
        # 玻璃高光
        wd.polygon([(20, 16), (42, 16), (70, h - 14), (48, h - 14)], fill=(255, 255, 255, 24))
        wimg.save(os.path.join(out_dir, fn))
        written.append(fn)

    make_window("win_warm.png", (128, 74, 30), (246, 188, 104), (132, 76, 34), (24, 20, 16), (196, 148, 92), tv=False)
    make_window("win_cool.png", (66, 104, 126), (170, 220, 236), (72, 100, 118), (18, 22, 26), (150, 196, 212), tv=True)

    # 远景天际线窗格：密网格、低饱和、低亮率，避免大色块棋盘感
    sw, sh = 512, 1024
    sky = Image.new("RGB", (sw, sh), (11, 15, 23))
    sd = ImageDraw.Draw(sky)
    cols, rows = 24, 44
    cw, chh = sw / cols, sh / rows
    # 竖向幕墙分格底色
    for c in range(cols):
        tone = 15 + (c % 4) * 2
        sd.rectangle([int(c * cw), 0, int((c + 1) * cw), sh], fill=(tone, tone + 5, tone + 12))
    for r in range(rows):
        for c in range(cols):
            x0, y0 = int(c * cw) + 3, int(r * chh) + 3
            x1, y1 = int((c + 1) * cw) - 3, int((r + 1) * chh) - 3
            t = rnd.random()
            if t < 0.14:
                base = (236, 186, 118) if rnd.random() < 0.72 else (182, 212, 236)
                k = rnd.uniform(0.38, 0.82)
                col = tuple(int(v * k) for v in base)
            elif t < 0.30:
                col = (34, 42, 56)
            elif t < 0.36:
                col = (22, 28, 40)
            else:
                col = (12, 17, 26)
            sd.rectangle([x0, y0, x1, y1], fill=col)
            # 地毯/窗台暗边
            if t >= 0.14:
                sd.line([(x0, y1 - 1), (x1, y1 - 1)], fill=(8, 11, 17), width=1)
    sky.save(os.path.join(out_dir, "skyline_windows.png"))
    written.append("skyline_windows.png")
    print("signs:", written)
    return written


def main():
    here = os.path.dirname(os.path.abspath(__file__))
    game_root = os.path.dirname(os.path.dirname(here))  # game/
    repo_root = os.path.dirname(game_root)
    out_dir = os.path.join(game_root, "Assets", "Models", "EbikeDetail")
    os.makedirs(out_dir, exist_ok=True)
    parts = build_parts()
    manifest = {
        "asset": "EB_电鸡精细",
        "kind": "vehicle_scooter_with_rider",
        "source": "自制程序化几何（本项目自有代码）",
        "license": "本仓库自有授权，可商用；无第三方素材、无 AI 生成素材、无附加限制",
        "generator": "game/Tools/Art/generate_art_assets.py",
        "units": "meter",
        "forward": "+Z（M0 骑行前进方向）",
        "origin": "底部中心（y=0）",
        "materials": {
            "Body": "哑光车漆（场景按变体替换颜色）",
            "Dark": "黑色橡胶/塑料/碳纤质感",
            "Metal": "铝合金车架/轮辋/货架",
            "Tire": "橡胶轮胎",
            "LightFront": "前灯/仪表/转向灯（暖白自发光）",
            "LightRear": "尾灯（红色自发光）",
            "Shirt": "骑手/外卖员上衣（场景按变体替换颜色）",
            "Pants": "骑手裤子",
            "Skin": "皮肤",
            "Helmet": "头盔外壳（场景按变体替换颜色）",
        },
        "parts": {},
    }
    total_tris = 0
    for name, part in parts.items():
        stats = write_obj(os.path.join(out_dir, name + ".obj"), part)
        manifest["parts"][name] = {"material": part["material"], **stats}
        total_tris += stats["triangles"]
    manifest["total_triangles"] = total_tris
    manifest["total_faces"] = sum(v["faces"] for v in manifest["parts"].values())
    manifest["rider_meshes_centered_for_bones"] = False
    with open(os.path.join(out_dir, "manifest.json"), "w", encoding="utf-8", newline="\n") as f:
        json.dump(manifest, f, ensure_ascii=False, indent=2)
    with open(os.path.join(here, "manifest.json"), "w", encoding="utf-8", newline="\n") as f:
        json.dump(manifest, f, ensure_ascii=False, indent=2)
    tex_dir = os.path.join(game_root, "Assets", "Textures", "M0Art")
    generate_signs(tex_dir)
    print("parts=%d total_triangles=%d out=%s" % (len(parts), total_tris, out_dir))


if __name__ == "__main__":
    main()