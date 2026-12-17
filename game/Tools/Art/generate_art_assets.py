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


def loft_y(sections, seg=20, cap=True):
    """沿 Y 轴放样的椭圆截面壳体（人体躯干/衣身）。sections: [(y, cx, cz, rx, rz), ...] 从下到上。"""
    n = len(sections)
    verts, norms, uvs, faces = [], [], [], []
    for i, (y, cx, cz, rx, rz) in enumerate(sections):
        i0 = max(0, i - 1)
        i1 = min(n - 1, i + 1)
        dy = sections[i1][0] - sections[i0][0]
        if abs(dy) < 1e-6:
            dy = 1e-3
        drx = (sections[i1][3] - sections[i0][3]) / dy
        drz = (sections[i1][4] - sections[i0][4]) / dy
        dcx = (sections[i1][1] - sections[i0][1]) / dy
        dcz = (sections[i1][2] - sections[i0][2]) / dy
        for s in range(seg):
            th = 2 * math.pi * s / seg
            ct, st = math.cos(th), math.sin(th)
            x = cx + rx * ct
            z = cz + rz * st
            verts.append((x, y, z))
            nx, nz = ct / max(rx, 1e-4), st / max(rz, 1e-4)
            ny = -(nx * (dcx + drx * ct) + nz * (dcz + drz * st)) / max(1.0, abs(drx) + abs(drz) + abs(dcx) + abs(dcz))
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
            y, cx, cz, rx, rz = end
            center = len(verts)
            verts.append((cx, y, cz))
            norms.append((0.0, -1.0 if idx == 0 else 1.0, 0.0))
            uvs.append((0.5, 0.5))
            base = idx * (n - 1) * seg
            for s in range(seg):
                s2 = (s + 1) % seg
                faces.append((center, base + s2, base + s) if idx == 0 else (center, base + s, base + s2))
    return Prim(verts, norms, uvs, faces)


def torus_y(cx, cy, cz, rx, rz, r, seg=28, tube_seg=10):
    """绕 Y 轴的水平椭圆环（衣领/头盔沿/减震弹簧）。"""
    verts, norms, uvs, faces = [], [], [], []
    for i in range(seg):
        th = 2 * math.pi * i / seg
        ct, st = math.cos(th), math.sin(th)
        ring = (cx + rx * ct, cy, cz + rz * st)
        rdir = _norm((rx * ct, 0.0, rz * st))
        for j in range(tube_seg):
            ph = 2 * math.pi * j / tube_seg
            n = _norm((rdir[0] * math.cos(ph), math.sin(ph), rdir[2] * math.cos(ph)))
            verts.append((ring[0] + r * n[0], ring[1] + r * n[1], ring[2] + r * n[2]))
            norms.append(n)
            uvs.append((i / seg, j / tube_seg))
    for i in range(seg):
        i2 = (i + 1) % seg
        for j in range(tube_seg):
            j2 = (j + 1) % tube_seg
            faces.append((i * tube_seg + j, i * tube_seg + j2, i2 * tube_seg + j2, i2 * tube_seg + j))
    return Prim(verts, norms, uvs, faces)


def capsule(p0, p1, r0, r1, seg=14, cap_rings=4):
    """任意方向胶囊体（圆润肩/肘/膝，避免球关节人偶感）。"""
    axv = (p1[0] - p0[0], p1[1] - p0[1], p1[2] - p0[2])
    length = math.sqrt(sum(c * c for c in axv))
    if length < 1e-9:
        return Prim([], [], [], [])
    ax = _norm(axv)
    helper = (0.0, 1.0, 0.0) if abs(ax[1]) < 0.9 else (1.0, 0.0, 0.0)
    uvec = _norm((ax[1] * helper[2] - ax[2] * helper[1],
                  ax[2] * helper[0] - ax[0] * helper[2],
                  ax[0] * helper[1] - ax[1] * helper[0]))
    vvec = (ax[1] * uvec[2] - ax[2] * uvec[1],
            ax[2] * uvec[0] - ax[0] * uvec[2],
            ax[0] * uvec[1] - ax[1] * uvec[0])
    slope = (r0 - r1) / length
    rings = []  # (center, radius, axial_normal_component)
    for k in range(1, cap_rings + 1):
        a = math.pi * 0.5 * k / cap_rings
        off = -r0 * math.cos(a)
        rings.append(((p0[0] + ax[0] * off, p0[1] + ax[1] * off, p0[2] + ax[2] * off), r0 * math.sin(a), -math.cos(a)))
    rings.append((p0, r0, 0.0))
    rings.append((p1, r1, 0.0))
    for k in range(cap_rings - 1, 0, -1):
        a = math.pi * 0.5 * k / cap_rings
        off = r1 * math.cos(a)
        rings.append(((p1[0] + ax[0] * off, p1[1] + ax[1] * off, p1[2] + ax[2] * off), r1 * math.sin(a), math.cos(a)))
    verts, norms, uvs, faces = [], [], [], []
    for ri, (c, r, na) in enumerate(rings):
        for i in range(seg):
            th = 2 * math.pi * i / seg
            d = (uvec[0] * math.cos(th) + vvec[0] * math.sin(th),
                 uvec[1] * math.cos(th) + vvec[1] * math.sin(th),
                 uvec[2] * math.cos(th) + vvec[2] * math.sin(th))
            n = _norm((d[0] + ax[0] * (slope + na), d[1] + ax[1] * (slope + na), d[2] + ax[2] * (slope + na)))
            verts.append((c[0] + r * d[0], c[1] + r * d[1], c[2] + r * d[2]))
            norms.append(n)
            uvs.append((i / seg, ri / max(1, len(rings) - 1)))
    for ri in range(len(rings) - 1):
        for i in range(seg):
            i2 = (i + 1) % seg
            faces.append((ri * seg + i, ri * seg + i2, (ri + 1) * seg + i2, (ri + 1) * seg + i))
    # 两端极点补扇面
    for end, (pc, r, sign) in enumerate(((p0, r0, -1.0), (p1, r1, 1.0))):
        center = len(verts)
        verts.append((pc[0] + ax[0] * r * sign, pc[1] + ax[1] * r * sign, pc[2] + ax[2] * r * sign))
        norms.append((ax[0] * sign, ax[1] * sign, ax[2] * sign))
        uvs.append((0.5, 0.0 if end == 0 else 1.0))
        ring_base = 0 if end == 0 else (len(rings) - 1) * seg
        for i in range(seg):
            i2 = (i + 1) % seg
            faces.append((center, ring_base + i, ring_base + i2) if end == 0 else (center, ring_base + i2, ring_base + i))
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
    # 脚踏防滑筋（9 道）
    for k in range(9):
        dark.append(box(0.0, 0.3335, -0.115 + k * 0.048, 0.232, 0.010, 0.020, taper=0.96))
    # 链条护罩（左侧）
    dark.append(box(-0.118, 0.245, -0.300, 0.028, 0.095, 0.360, taper=0.78))
    # 后制动油管沿车架
    dark.append(cylinder((0.105, 0.760, -0.430), (0.090, 0.430, -0.560), 0.006, 6))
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
    # 后双筒减震：金属杆 + 弹簧圈
    for sx in (-1.0, 1.0):
        cx = sx * 0.098
        metal.append(cylinder((cx, 0.300, -0.592), (cx * 0.94, 0.660, -0.470), 0.010, 8))
        for k in range(7):
            cy = 0.330 + k * 0.043
            cz = -0.580 + k * 0.0158
            metal.append(torus_y(cx - sx * 0.0015 * k, cy, cz, 0.028, 0.028, 0.0065, seg=14, tube_seg=6))
        metal.append(cylinder((cx * 0.96, 0.612, -0.490), (cx * 0.94, 0.672, -0.466), 0.026, 10))
    # 后乘员脚踏
    for sx in (-1.0, 1.0):
        metal.append(cylinder((sx * 0.140, 0.360, -0.205), (sx * 0.225, 0.360, -0.205), 0.012, 8))
        metal.append(cylinder((sx * 0.165, 0.360, -0.205), (sx * 0.215, 0.360, -0.205), 0.018, 10))
    # 脚踏侧裙金属饰条
    for sx in (-1.0, 1.0):
        metal.append(box(sx * 0.147, 0.348, 0.070, 0.012, 0.018, 0.410))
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
        # 握把防滑纹（三道细环）
        for gk in (-0.028, 0.0, 0.028):
            gx = sx * (0.238 + gk)
            gz = 0.445 - gk * 0.36
            steer_dark.append(torus(gx, 0.994, 0.445, 0.0235, 0.0045, 0.0, 2 * math.pi, 14, 6))
        # 刹车线：把端弯管下行到前叉
        cable_pts = [(sx * 0.205, 1.004, 0.472), (sx * 0.178, 0.905, 0.498), (sx * 0.135, 0.800, 0.528), (sx * 0.102, 0.705, 0.542)]
        for ci in range(len(cable_pts) - 1):
            steer_dark.append(cylinder(cable_pts[ci], cable_pts[ci + 1], 0.0045, 6))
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
    # 2026-12-17 深度打磨：用连续放样衣身 + 胶囊四肢替代球+圆柱拼接，消除「人偶感」
    # 上衣：放样衣身（下摆微张、肩线圆顺收向领口）+ 领圈 + 胶囊双臂
    shirt = []
    shirt.append(loft_y([
        (0.952, 0.0, -0.164, 0.154, 0.103),
        (0.975, 0.0, -0.162, 0.160, 0.109),
        (1.040, 0.0, -0.154, 0.158, 0.108),
        (1.115, 0.0, -0.143, 0.164, 0.111),
        (1.200, 0.0, -0.126, 0.174, 0.113),
        (1.285, 0.0, -0.104, 0.186, 0.112),
        (1.350, 0.0, -0.082, 0.196, 0.105),
        (1.402, 0.0, -0.064, 0.186, 0.094),
        (1.438, 0.0, -0.054, 0.142, 0.080),
        (1.462, 0.0, -0.048, 0.080, 0.068),
    ], seg=22))
    # 立领/领圈
    shirt.append(torus_y(0.0, 1.452, -0.047, 0.078, 0.066, 0.0145, seg=22, tube_seg=8))
    # 门襟压条（沿衣身前后曲面的细窄凸起）
    shirt.append(loft_y([
        (1.000, 0.0, -0.049, 0.009, 0.006),
        (1.120, 0.0, -0.028, 0.009, 0.006),
        (1.280, 0.0, 0.010, 0.009, 0.006),
        (1.390, 0.0, 0.027, 0.008, 0.005),
        (1.438, 0.0, 0.019, 0.007, 0.004),
    ], seg=8))
    # 左胸口袋（极浅浮起，避免整件上衣过于光滑）
    shirt.append(box(0.072, 1.262, 0.004, 0.070, 0.072, 0.014, taper=0.94, rot_x=-11.0))
    for sx in (-1.0, 1.0):
        shoulder = (sx * 0.178, 1.352, -0.060)
        elbow = (sx * 0.226, 1.116, 0.030)
        wrist = (sx * 0.236, 0.998, 0.410)
        # 肩到肘到腕：胶囊形袖子（连续圆润）
        shirt.append(capsule(shoulder, elbow, 0.056, 0.048, seg=14, cap_rings=5))
        shirt.append(capsule(elbow, wrist, 0.048, 0.038, seg=14, cap_rings=5))
        # 袖口罗纹
        fa = (wrist[0] - elbow[0], wrist[1] - elbow[1], wrist[2] - elbow[2])
        fl = math.sqrt(sum(c * c for c in fa))
        fd = (fa[0] / fl, fa[1] / fl, fa[2] / fl)
        cuff_a = (wrist[0] - fd[0] * 0.052, wrist[1] - fd[1] * 0.052, wrist[2] - fd[2] * 0.052)
        shirt.append(cylinder(cuff_a, wrist, 0.042, 14, r1=0.039))
    add("Rider_Shirt", MAT_SHIRT, shirt)

    # 裤子：骨盆 + 胶囊双腿（连续大腿/小腿曲线）+ 裤脚
    pants = []
    pants.append(ellipsoid(0.0, 0.940, -0.160, 0.152, 0.100, 0.114, seg=18, rings=10))
    for sx in (-1.0, 1.0):
        hip = (sx * 0.090, 0.936, -0.140)
        knee = (sx * 0.130, 0.720, 0.075)
        ankle = (sx * 0.136, 0.392, 0.068)
        pants.append(capsule(hip, knee, 0.082, 0.064, seg=14, cap_rings=5))
        pants.append(capsule(knee, ankle, 0.064, 0.046, seg=14, cap_rings=5))
        # 裤脚盖住脚踝（微喇叭）
        pants.append(cylinder((ankle[0], ankle[1] + 0.048, ankle[2]), (ankle[0], ankle[1] - 0.018, ankle[2] + 0.008), 0.050, 14, r1=0.053))
    add("Rider_Pants", MAT_PANTS, pants)

    # 深色：运动鞋 + 手套 + 腰带 + 五官/头发
    rd = []
    for sx in (-1.0, 1.0):
        # 鞋面 / 鞋头 / 后跟 / 鞋底
        rd.append(ellipsoid(sx * 0.136, 0.352, 0.122, 0.050, 0.040, 0.108, seg=14, rings=8))
        rd.append(ellipsoid(sx * 0.136, 0.332, 0.196, 0.045, 0.026, 0.050, seg=12, rings=8))
        rd.append(ellipsoid(sx * 0.136, 0.372, 0.042, 0.047, 0.044, 0.056, seg=12, rings=8))
        rd.append(box(sx * 0.136, 0.338, 0.125, 0.094, 0.016, 0.212, taper=0.92))
        for lk in range(3):
            rd.append(box(sx * 0.136, 0.382 + lk * 0.003, 0.098 + lk * 0.030, 0.052, 0.007, 0.012, rot_x=18.0))
        # 手套：掌背 + 握指 + 拇指（包住握把，不再是圆球）
        rd.append(ellipsoid(sx * 0.240, 1.006, 0.432, 0.035, 0.022, 0.050, seg=12, rings=8))
        rd.append(ellipsoid(sx * 0.246, 0.980, 0.430, 0.029, 0.022, 0.046, seg=12, rings=8))
        rd.append(ellipsoid(sx * 0.214, 0.992, 0.452, 0.017, 0.020, 0.027, seg=10, rings=6))
    rd.append(ellipsoid(0.0, 0.975, -0.162, 0.164, 0.024, 0.110, seg=18, rings=4))  # 腰带
    # 面部：眼睛 + 眉毛 + 嘴线 + 鬓角/后发
    for sx in (-1.0, 1.0):
        rd.append(ellipsoid(sx * 0.031, 1.576, 0.062, 0.0115, 0.0065, 0.009, seg=10, rings=6))
        rd.append(box(sx * 0.031, 1.589, 0.062, 0.028, 0.0052, 0.008, rot_z=-sx * 7.0))
        rd.append(box(sx * 0.0765, 1.556, -0.004, 0.009, 0.052, 0.021, rot_z=sx * 2.0))
    rd.append(box(0.0, 1.507, 0.0675, 0.040, 0.0050, 0.009))
    rd.append(ellipsoid(0.0, 1.548, -0.072, 0.072, 0.064, 0.040, seg=14, rings=8))
    add("Rider_Dark", MAT_DARK, rd)

    # 皮肤：脖子 + 头 + 下颌 + 耳朵 + 鼻
    skin = []
    skin.append(cylinder((0.0, 1.402, -0.058), (0.0, 1.505, -0.036), 0.047, 14, r1=0.045))
    skin.append(ellipsoid(0.0, 1.558, -0.022, 0.079, 0.103, 0.091, seg=18, rings=12))
    skin.append(ellipsoid(0.0, 1.514, 0.004, 0.061, 0.048, 0.064, seg=16, rings=10))
    for sx in (-1.0, 1.0):
        skin.append(ellipsoid(sx * 0.080, 1.552, -0.028, 0.015, 0.028, 0.020, seg=10, rings=6))
    skin.append(ellipsoid(0.0, 1.546, 0.060, 0.016, 0.022, 0.024, seg=12, rings=8))
    add("Rider_Skin", MAT_SKIN, skin)

    # 头盔：半盔壳体 + 后扰流 + 短帽檐 + 贴面护耳（取消夸张大圆护耳）
    helmet = []
    helmet.append(ellipsoid(0.0, 1.626, -0.052, 0.116, 0.112, 0.124, seg=20, rings=12, rot_x=-5.0))
    helmet.append(ellipsoid(0.0, 1.600, -0.140, 0.076, 0.040, 0.034, seg=16, rings=8))
    helmet.append(box(0.0, 1.668, 0.062, 0.176, 0.016, 0.058, taper=0.86, rot_x=-14.0))
    add("Rider_Helmet", MAT_HELMET, helmet)

    helmet_trim = []
    # 盔沿防撞胶条（前部收进脸内侧，避免在眼睛处形成黑带）
    helmet_trim.append(torus_y(0.0, 1.566, -0.050, 0.104, 0.076, 0.010, seg=26, tube_seg=8))
    # 后脑横向饰条 + 顶部两条通风槽
    helmet_trim.append(box(0.0, 1.618, -0.176, 0.105, 0.014, 0.012, rot_x=-8.0))
    for sx in (-0.038, 0.038):
        helmet_trim.append(box(sx, 1.719, -0.060, 0.024, 0.010, 0.110, rot_x=-12.0))
    # 下巴系带 + 侧铰链铆钉
    for sx in (-1.0, 1.0):
        helmet_trim.append(cylinder((sx * 0.103, 1.572, -0.026), (sx * 0.058, 1.440, -0.004), 0.0060, 8))
        helmet_trim.append(ellipsoid(sx * 0.112, 1.582, -0.050, 0.009, 0.011, 0.011, seg=10, rings=6))
    # 前额黑色护目镜条（帽檐上方收窄）
    helmet_trim.append(box(0.0, 1.652, 0.050, 0.142, 0.016, 0.022, taper=0.92, rot_x=-14.0))
    # 后部小沿
    helmet_trim.append(box(0.0, 1.540, -0.158, 0.136, 0.014, 0.050, taper=0.85))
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
        ("sign_food.png", "肠粉 · 生滚粥 · 夜宵", (168, 26, 22), (255, 226, 150)),
        ("sign_tea.png", "奶茶 · 柠檬茶 · 糖水", (14, 96, 108), (235, 250, 245)),
        ("sign_service.png", "修车 · 换电", (22, 42, 88), (255, 214, 120)),
        ("sign_conv.png", "24h · 便利店", (150, 32, 28), (255, 246, 222)),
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

    # 竖招牌（竖排文字，独立贴图；避免横排招牌被拉伸成竖条）
    vspecs = [
        ("sign_v_tea.png", "奶茶柠檬茶", (14, 96, 108), (235, 250, 245)),
        ("sign_v_food.png", "肠粉夜宵", (168, 26, 22), (255, 226, 150)),
        ("sign_v_service.png", "修车换电", (22, 42, 88), (255, 214, 120)),
        ("sign_v_conv.png", "便利店", (176, 38, 30), (255, 246, 222)),
    ]
    for fn, chars, bg, fg in vspecs:
        vw, vh = 256, 768
        vimg = Image.new("RGB", (vw, vh), bg)
        vd = ImageDraw.Draw(vimg)
        vd.rectangle([8, 8, vw - 9, vh - 9], outline=fg, width=5)
        vd.rectangle([18, 18, vw - 19, vh - 19], outline=tuple(int(c * 0.65 + b * 0.35) for c, b in zip(bg, fg)), width=2)
        n = len(chars)
        step = (vh - 88) // n
        vfont = None
        for sz in (112, 104, 96, 84):
            try:
                vfont = ImageFont.truetype(font_path, sz)
                break
            except Exception:
                vfont = None
        if vfont is None:
            vfont = ImageFont.load_default()
        for i, ch in enumerate(chars):
            tb = vd.textbbox((0, 0), ch, font=vfont)
            cw_, ch_ = tb[2] - tb[0], tb[3] - tb[1]
            cy_ = 44 + step * i + (step - ch_) / 2
            vd.text(((vw - cw_) / 2 - tb[0], cy_ - tb[1]), ch, font=vfont, fill=fg)
        for dy in (28, vh - 28):
            vd.ellipse([vw // 2 - 9, dy - 9, vw // 2 + 9, dy + 9], fill=fg)
        vimg.save(os.path.join(out_dir, fn))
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

    def glass_finish(img, d, w=512, h=256, frame_x=(0, 12, 248, 262, 488, 500)):
        # 玻璃反光斜带 + 边框
        for rx in range(-40, w, 150):
            d.polygon([(rx, 0), (rx + 22, 0), (rx + 112, h), (rx + 84, h)], fill=(255, 255, 255, 16))
        for fx0, fx1 in ((0, 12), (248, 262), (w - 12, w)):
            d.rectangle([fx0, 0, fx1, h], fill=(16, 17, 20, 255))
        d.line([(0, 242), (w, 242)], fill=(14, 14, 16, 255), width=5)

    def new_canvas(top, mid, bot):
        w, h = 512, 256
        arr = vgrad(w, h, [(0.0, top), (0.42, mid), (1.0, bot)])
        arr = grain(arr, 4.5, arng)
        img = Image.fromarray(np.uint8(np.clip(arr, 0, 255)), "RGB")
        return img, ImageDraw.Draw(img, "RGBA"), w, h

    # ---- 餐饮小店（肠粉/夜宵）：明档厨房 + 蒸笼热气 + 吊灯 + 圆凳 ----
    img, d, w, h = new_canvas((92, 50, 24), (240, 158, 78), (84, 44, 20))
    d.rectangle([0, 0, w, 24], fill=(28, 20, 14, 255))
    for lx in (92, 256, 420):
        d.ellipse([lx - 46, 4, lx + 46, 44], fill=(255, 208, 128, 70))
        d.polygon([(lx - 20, 14), (lx + 20, 14), (lx + 30, 34), (lx - 30, 34)], fill=(36, 26, 18, 255))
        d.rectangle([lx - 5, 34, lx + 5, 42], fill=(255, 232, 176, 255))
    # 明档窗口
    d.rectangle([26, 62, 176, 142], fill=(255, 196, 102, 255), outline=(40, 24, 14, 255), width=4)
    d.ellipse([78, 78, 122, 132], fill=(74, 46, 28, 230))  # 厨师剪影
    d.ellipse([84, 68, 116, 96], fill=(64, 40, 24, 230))
    for sx_ in (48, 148):
        d.ellipse([sx_ - 14, 118, sx_ + 14, 140], fill=(206, 150, 96, 230))
        for k in range(3):
            d.arc([sx_ - 16 + k * 2, 104 - k * 6, sx_ + 16 - k * 2, 126 - k * 6], 200, 340, fill=(255, 244, 220, 130), width=3)
    # 后墙菜单牌
    for i in range(3):
        mx = 196 + i * 66
        d.rectangle([mx, 44, mx + 54, 104], fill=(255, 226, 164, 240), outline=(96, 40, 20, 255), width=2)
        for ly in range(56, 98, 11):
            d.line([(mx + 7, ly), (mx + 47, ly)], fill=(146, 58, 26, 220), width=2)
    # 长柜台
    d.rectangle([184, 166, 488, 240], fill=(72, 42, 22, 255), outline=(24, 14, 9, 255), width=3)
    d.rectangle([184, 158, 488, 174], fill=(238, 188, 116, 255))
    for px in range(206, 470, 34):
        d.line([(px, 180), (px, 236)], fill=(46, 26, 14, 160), width=2)
    # 蒸笼叠
    for k in range(3):
        cx_, cy_ = 352, 154 - k * 15
        d.rectangle([cx_ - 42, cy_ - 10, cx_ + 42, cy_ + 4], fill=(206, 160, 92, 255), outline=(92, 60, 30, 255), width=2)
        d.line([(cx_ - 40, cy_ - 3), (cx_ + 40, cy_ - 3)], fill=(128, 88, 44, 200), width=2)
    for sxc in (216, 292):
        d.rectangle([sxc - 5, 198, sxc + 5, 236], fill=(32, 22, 16, 255))
        d.ellipse([sxc - 26, 182, sxc + 26, 202], fill=(176, 54, 34, 255), outline=(60, 20, 12, 255), width=2)
    glass_finish(img, d)
    img.save(os.path.join(out_dir, "shop_food.png"))
    written.append("shop_food.png")

    # ---- 奶茶/柠檬茶店：浅绿吧台 + 菜单灯箱 + 茶桶 + 柠檬与绿植 ----
    img, d, w, h = new_canvas((22, 78, 82), (150, 214, 204), (48, 112, 110))
    d.rectangle([0, 0, w, 22], fill=(16, 42, 44, 255))
    for lx in (108, 256, 404):
        d.line([(lx, 0), (lx, 30)], fill=(20, 34, 34, 255), width=3)
        d.pieslice([lx - 26, 16, lx + 26, 56], 180, 360, fill=(250, 244, 220, 255), outline=(20, 34, 34, 255), width=2)
        d.ellipse([lx - 10, 40, lx + 10, 48], fill=(255, 236, 170, 255))
    # 后墙菜单灯箱（3 块，带饮品杯图标）
    for i in range(3):
        mx = 178 + i * 78
        d.rectangle([mx, 34, mx + 68, 108], fill=(248, 246, 232, 248), outline=(28, 68, 68, 255), width=3)
        d.polygon([(mx + 22, 48), (mx + 46, 48), (mx + 42, 70), (mx + 26, 70)], fill=(214, 150, 64, 230))
        d.line([(mx + 34, 48), (mx + 34, 38)], fill=(60, 120, 110, 255), width=3)
        for ly in range(78, 102, 9):
            d.line([(mx + 8, ly), (mx + 60, ly)], fill=(54, 88, 84, 210), width=2)
    # 吧台（奶油色台面 + 浅绿柜体）
    d.rectangle([168, 164, 488, 240], fill=(66, 136, 128, 255), outline=(18, 44, 42, 255), width=3)
    d.rectangle([164, 154, 492, 170], fill=(242, 236, 214, 255))
    for px in range(190, 480, 42):
        d.line([(px, 174), (px, 236)], fill=(42, 102, 96, 220), width=2)
    # 茶桶两台 + 杯子叠
    for bx, col in ((226, (196, 124, 52)), (300, (226, 184, 88))):
        d.rounded_rectangle([bx - 22, 96, bx + 22, 160], radius=6, fill=(226, 236, 232, 255), outline=(36, 74, 74, 255), width=3)
        d.rectangle([bx - 16, 114, bx + 16, 156], fill=col + (235,))
        d.rectangle([bx - 8, 130, bx + 8, 144], fill=(250, 250, 240, 220))
    for k in range(5):
        d.rectangle([384, 136 - k * 7, 412, 143 - k * 7], fill=(246, 246, 238, 240), outline=(80, 120, 114, 180), width=1)
    # 左侧海报 + 绿植
    d.rectangle([26, 54, 126, 150], fill=(246, 224, 118, 245), outline=(30, 84, 78, 255), width=3)
    d.ellipse([54, 74, 98, 118], fill=(250, 204, 56, 255), outline=(170, 126, 26, 255), width=2)
    d.line([(76, 74), (76, 118)], fill=(170, 126, 26, 200), width=2)
    d.rectangle([34, 128, 118, 142], fill=(28, 82, 76, 230))
    d.polygon([(40, 160), (64, 160), (58, 204), (46, 204)], fill=(184, 146, 106, 255))
    for ang in (-50, -20, 10, 40):
        d.line([(52, 160), (52 + int(30 * math.sin(math.radians(ang))), 160 - int(38 * math.cos(math.radians(ang))))], fill=(34, 108, 62, 255), width=5)
    glass_finish(img, d)
    img.save(os.path.join(out_dir, "shop_tea.png"))
    written.append("shop_tea.png")

    # ---- 社区便利店：冷白灯光 + 玻璃门 + 彩色货架 + 促销海报 ----
    img, d, w, h = new_canvas((206, 224, 228), (246, 250, 246), (156, 176, 180))
    d.rectangle([0, 0, w, 22], fill=(58, 78, 84, 255))
    for lx in (64, 176, 288, 400, 492):
        d.rectangle([lx - 46, 4, lx + 46, 14], fill=(250, 254, 255, 255))
    # 四组玻璃门冷柜/货架
    for gi in range(4):
        gx = 22 + gi * 120
        d.rectangle([gx, 38, gx + 104, 226], fill=(226, 244, 248, 255), outline=(54, 76, 82, 255), width=4)
        d.rectangle([gx + 5, 44, gx + 99, 68], fill=(236, 90, 58, 242))
        d.rectangle([gx + 12, 50, gx + 92, 62], fill=(255, 240, 214, 242))
        for row in range(4):
            sy = 84 + row * 34
            d.rectangle([gx + 5, sy + 26, gx + 99, sy + 30], fill=(120, 150, 158, 255))
            px = gx + 10
            while px < gx + 92:
                bw_ = arng.choice([8, 10, 13])
                bh_ = arng.choice([15, 18, 22])
                col = arng.choice([(228, 74, 58), (246, 196, 70), (66, 154, 110), (72, 132, 198), (238, 236, 224), (214, 118, 178)])
                d.rectangle([px, sy + 26 - bh_, px + bw_, sy + 26], fill=col + (238,))
                d.rectangle([px + 1, sy + 26 - bh_ + 4, px + bw_ - 1, sy + 26 - bh_ + 9], fill=(255, 255, 255, 180))
                px += bw_ + 3
        d.rectangle([gx + 46, 112, gx + 58, 214], fill=(84, 106, 112, 255))
    # 收银台与热食柜
    d.rectangle([12, 196, 152, 242], fill=(56, 96, 104, 255), outline=(20, 42, 46, 255), width=3)
    d.rectangle([20, 184, 96, 200], fill=(255, 182, 92, 242))
    d.rectangle([108, 162, 146, 198], fill=(40, 62, 68, 255))
    d.rectangle([114, 168, 140, 186], fill=(128, 224, 232, 238))
    # 顶部促销吊牌
    for k, col in enumerate(((232, 64, 46), (250, 196, 58))):
        px0 = 190 + k * 148
        d.polygon([(px0, 26), (px0 + 118, 26), (px0 + 108, 56), (px0 + 10, 56)], fill=col + (242,))
        d.line([(px0 + 16, 42), (px0 + 100, 42)], fill=(255, 248, 230, 220), width=4)
    glass_finish(img, d)
    img.save(os.path.join(out_dir, "shop_conv.png"))
    written.append("shop_conv.png")

    # ---- 修车铺：半开卷闸 + 工具墙 + 举升机上的电鸡剪影 + 轮胎堆 ----
    img, d, w, h = new_canvas((38, 40, 46), (104, 92, 78), (44, 42, 40))
    # 上方半卷起的卷闸
    d.rectangle([0, 0, w, 42], fill=(92, 96, 102, 255))
    for y in range(6, 42, 8):
        d.line([(0, y), (w, y)], fill=(34, 36, 40, 240), width=3)
        d.line([(0, y + 2), (w, y + 2)], fill=(166, 170, 176, 90), width=1)
    d.rectangle([0, 42, w, 48], fill=(24, 25, 28, 255))
    # 工作灯
    for lx in (128, 384):
        d.line([(lx, 48), (lx, 70)], fill=(20, 20, 22, 255), width=3)
        d.ellipse([lx - 42, 60, lx + 42, 108], fill=(255, 214, 146, 60))
        d.polygon([(lx - 14, 66), (lx + 14, 66), (lx + 20, 80), (lx - 20, 80)], fill=(36, 32, 26, 255))
        d.rectangle([lx - 22, 78, lx + 22, 82], fill=(255, 236, 180, 255))
    # 后墙工具挂板
    d.rectangle([34, 60, 208, 140], fill=(58, 54, 48, 255), outline=(24, 22, 20, 255), width=4)
    for k in range(9):
        tx = 48 + k * 17
        th_ = arng.choice([22, 28, 34])
        d.line([(tx, 68), (tx, 68 + th_)], fill=(188, 190, 194, 230), width=3)
        d.ellipse([tx - 4, 64, tx + 4, 72], fill=(206, 208, 212, 230))
    # 电鸡剪影（举升台上侧视）
    d.rectangle([236, 124, 430, 134], fill=(70, 68, 64, 255))
    d.rectangle([262, 122, 262 + 10, 180], fill=(44, 42, 40, 255))
    d.rectangle([408, 122, 418, 180], fill=(44, 42, 40, 255))
    d.rounded_rectangle([262, 88, 398, 126], radius=10, fill=(50, 54, 62, 255))
    d.rectangle([270, 74, 344, 92], fill=(28, 28, 32, 255))
    d.line([(384, 88), (406, 58)], fill=(60, 62, 68, 255), width=7)
    d.line([(396, 56), (420, 56)], fill=(28, 28, 32, 255), width=6)
    for wx in (288, 398):
        d.ellipse([wx - 24, 108, wx + 24, 156], fill=(24, 24, 26, 255), outline=(120, 122, 128, 255), width=5)
        d.ellipse([wx - 8, 124, wx + 8, 140], fill=(150, 152, 158, 255))
    # 左侧轮胎堆
    for k in range(3):
        d.ellipse([46, 176 + k * 16 - k * 2, 126, 224 + k * 16 - k * 2], fill=(26, 26, 28, 255), outline=(74, 74, 78, 255), width=5)
        d.ellipse([68, 192 + k * 16, 104, 220 + k * 16], fill=(50, 50, 54, 255))
    # 右侧工作台 + 零件
    d.rectangle([426, 158, 500, 238], fill=(66, 56, 44, 255), outline=(24, 20, 16, 255), width=3)
    d.rectangle([422, 150, 504, 164], fill=(116, 102, 82, 255))
    for k in range(3):
        d.rectangle([436 + k * 20, 130 + (k % 2) * 8, 452 + k * 20, 150], fill=(172, 64, 44, 230))
    for rx in range(-40, w, 150):
        d.polygon([(rx, 48), (rx + 22, 48), (rx + 112, h), (rx + 84, h)], fill=(255, 255, 255, 10))
    for fx0, fx1 in ((0, 12), (248, 262), (w - 12, w)):
        d.rectangle([fx0, 0, fx1, h], fill=(16, 17, 20, 255))
    d.line([(0, 242), (w, 242)], fill=(14, 14, 16, 255), width=5)
    img.save(os.path.join(out_dir, "shop_repair.png"))
    written.append("shop_repair.png")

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

    # 远景天际线窗格：低对比、低亮率、较大分格，远看是安静剪影而非噪点墙
    sw, sh = 512, 1024
    sky = Image.new("RGB", (sw, sh), (16, 20, 29))
    sd = ImageDraw.Draw(sky)
    cols, rows = 16, 30
    cw, chh = sw / cols, sh / rows
    # 竖向幕墙分格底色（相邻列轻微明暗差）
    for c in range(cols):
        tone = 18 + (c % 4) * 2
        sd.rectangle([int(c * cw), 0, int((c + 1) * cw), sh], fill=(tone, tone + 4, tone + 10))
    for r in range(rows):
        for c in range(cols):
            x0, y0 = int(c * cw) + 6, int(r * chh) + 7
            x1, y1 = int((c + 1) * cw) - 6, int((r + 1) * chh) - 7
            t = rnd.random()
            if t < 0.10:
                base = (224, 182, 128) if rnd.random() < 0.7 else (170, 196, 216)
                k = rnd.uniform(0.22, 0.50)
                col = tuple(int(v * k) for v in base)
            elif t < 0.24:
                col = (32, 39, 52)
            elif t < 0.32:
                col = (24, 30, 42)
            else:
                col = (19, 24, 35)
            sd.rectangle([x0, y0, x1, y1], fill=col)
            if t >= 0.10:
                sd.line([(x0, y1), (x1, y1)], fill=(12, 16, 24), width=2)
    # 轻雾化：让远处窗格更柔，避免摩尔纹
    sky = sky.filter(ImageFilter.GaussianBlur(1.1))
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