#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
深圳电鸡模拟器 · 主角电鸡高精度 V2（自制程序化几何 + 程序化 PBR 贴图，零外部素材）。

为什么有 V2
    2026-12-19 视觉复盘：主角电鸡虽然已有 20 个部件，但轮辋只有 6 根细辐条、
    刹车盘没有细节、后视镜是方块、轮胎没有胎纹、所有材质都是纯色。V2 只重做
    电鸡本体（不动骑手与外卖箱），把几何精度与材质层次推到可近景观赏的水平：

      - 轮胎：椭圆截面 + 交错斜向胎块 + 胎侧环；轮辋：5 分叉铸造辐条 + 花瓣刹车盘（前）
        + 轮毂电机散热鳍（后）；
      - 转向：上下联板、镀铬前叉内管 + 防尘套、环形镀铬大灯圈 + 透镜 + 日行灯眉、
        仪表屏、握把防滑环、刹车牛角与油杯、曲面后视镜（镜片/镜壳分材质）、转向灯；
      - 车身：座桶/腿挡/脚踏板曲面放样、后挡泥板弧形壳、侧围造型面、后货架、
        双筒弹簧减震（真实螺旋弹簧）、后平叉、后脚踏、侧撑、链条护罩、充电口盖；
      - 牌照：新增 Plate 材质与 EB_Plate 网格，深圳风格虚构号牌贴图（白底蓝字，注明游戏虚构）。

坐标约定（与 M0 一致）
    单位米；底部中心为原点（地面 y=0）；+Z 为车头；+X 为右；+Y 为上。

输出
    game/Assets/Models/EbikeDetail/EB_*.obj            （覆盖 V1 同名件 + 新增 EB_Plate.obj）
    game/Assets/Textures/EbikeDetail/Hero*.png        （可平铺法线/遮罩 + 牌照底色图）
    game/Assets/Models/EbikeDetail/manifest.json      （只更新电鸡部件，保留骑手/外卖箱条目）
    game/Tools/Ebike/manifest_hero_v2.json            （工程侧副本）
    game/Logs/ebike-hero-v2-generate.json             （生成统计，供验收）

用法
    python game/Tools/Ebike/generate_ebike_detail_v2.py
    python game/Tools/Ebike/generate_ebike_detail_v2.py --no-textures
"""

import hashlib
import json
import math
import os
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__)))))
GAME = os.path.join(ROOT, "game")
MODEL_DIR = os.path.join(GAME, "Assets", "Models", "EbikeDetail")
TEX_DIR = os.path.join(GAME, "Assets", "Textures", "EbikeDetail")
TOOL_DIR = os.path.dirname(os.path.abspath(__file__))
LOG_DIR = os.path.join(GAME, "Logs")

# ---------------------------------------------------------------------------
# 尺寸常量（与 V1 / 需求 12.7 保持一致，避免破坏骑手姿态与碰撞体）
# ---------------------------------------------------------------------------
WHEEL_R = 0.238
TIRE_TUBE_R = 0.034
RIM_R = 0.170
AXLE_Y = WHEEL_R
FRONT_Z = 0.600
REAR_Z = -0.600
TAU = 2.0 * math.pi

MAT_BODY = "Body"
MAT_DARK = "Dark"
MAT_METAL = "Metal"
MAT_TIRE = "Tire"
MAT_LIGHT_F = "LightFront"
MAT_LIGHT_R = "LightRear"
MAT_PLATE = "Plate"

# OBJ 部件 → 材质键（与 EbikeDetailPipeline.PartMaterial 对应）
PART_MATERIAL = {
    "EB_Body": MAT_BODY,
    "EB_Seat": MAT_DARK,
    "EB_Dark": MAT_DARK,
    "EB_Metal": MAT_METAL,
    "EB_LightRear": MAT_LIGHT_R,
    "EB_Plate": MAT_PLATE,
    "EB_Steer_Metal": MAT_METAL,
    "EB_Steer_Dark": MAT_DARK,
    "EB_Steer_Body": MAT_BODY,
    "EB_Steer_Light": MAT_LIGHT_F,
    "EB_Tire_F": MAT_TIRE,
    "EB_Rim_F": MAT_METAL,
    "EB_Tire_R": MAT_TIRE,
    "EB_Rim_R": MAT_METAL,
}

HERO_MATERIALS = {
    "Body": {
        "color": [0.285, 0.300, 0.320], "metallic": 0.35, "smoothness": 0.64,
        "normalMap": "HeroPaint_Normal.png", "bumpScale": 0.32,
        "notes": "哑光中灰金属漆（2026-12-19 经实拍校色，与 M0Art_Paint_Graphite 同属石墨灰系）；场景按变体替换为 M0Art_Paint_*（同挂本法线）",
    },
    "Dark": {
        "color": [0.024, 0.025, 0.028], "metallic": 0.0, "smoothness": 0.44,
        "normalMap": "HeroDark_Normal.png", "bumpScale": 0.55,
        "maskMap": "HeroDark_Mask.png",
        "notes": "细颗粒塑料/橡胶；遮罩 A 通道给平滑度轻微起伏",
    },
    "Metal": {
        "color": [0.560, 0.575, 0.600], "metallic": 1.0, "smoothness": 0.86,
        "normalMap": "HeroMetal_Normal.png", "bumpScale": 0.42,
        "maskMap": "HeroMetal_Mask.png",
        "notes": "拉丝铝/镀铬；遮罩 R=1 金属，A 通道拉丝高光变化",
    },
    "Tire": {
        "color": [0.015, 0.015, 0.017], "metallic": 0.0, "smoothness": 0.20,
        "normalMap": "HeroRubber_Normal.png", "bumpScale": 0.65,
        "notes": "硫化橡胶细颗粒",
    },
    "LightFront": {
        "color": [0.85, 0.82, 0.72], "metallic": 0.0, "smoothness": 0.60,
        "emission": [1.0, 0.92, 0.74], "emissionIntensity": 3.2,
        "notes": "大灯透镜 / 日行灯眉 / 仪表屏 / 前转向灯",
    },
    "LightRear": {
        "color": [0.16, 0.01, 0.01], "metallic": 0.0, "smoothness": 0.50,
        "emission": [1.0, 0.10, 0.06], "emissionIntensity": 3.8,
        "notes": "尾灯 / 后转向灯 / 后反光片",
    },
    "Plate": {
        "color": [0.86, 0.88, 0.90], "metallic": 0.0, "smoothness": 0.35,
        "baseMap": "HeroPlate_BaseColor.png",
        "notes": "白底蓝字虚构号牌（深圳风格），注明游戏虚构，非官方样式",
    },
}


# ---------------------------------------------------------------------------
# 基础数学 / 图元
# ---------------------------------------------------------------------------
def _norm(v):
    m = math.sqrt(v[0] * v[0] + v[1] * v[1] + v[2] * v[2])
    if m < 1e-12:
        return (0.0, 0.0, 0.0)
    return (v[0] / m, v[1] / m, v[2] / m)


def _add(a, b):
    return (a[0] + b[0], a[1] + b[1], a[2] + b[2])


def _sub(a, b):
    return (a[0] - b[0], a[1] - b[1], a[2] - b[2])


def _mul(a, s):
    return (a[0] * s, a[1] * s, a[2] * s)


def _cross(a, b):
    return (a[1] * b[2] - a[2] * b[1],
            a[2] * b[0] - a[0] * b[2],
            a[0] * b[1] - a[1] * b[0])


def _dot(a, b):
    return a[0] * b[0] + a[1] * b[1] + a[2] * b[2]


def _rot(v, rx=0.0, ry=0.0, rz=0.0):
    x, y, z = v
    if rz:
        c, s = math.cos(math.radians(rz)), math.sin(math.radians(rz))
        x, y = x * c - y * s, x * s + y * c
    if ry:
        c, s = math.cos(math.radians(ry)), math.sin(math.radians(ry))
        x, z = x * c + z * s, -x * s + z * c
    if rx:
        c, s = math.cos(math.radians(rx)), math.sin(math.radians(rx))
        y, z = y * c - z * s, y * s + z * c
    return (x, y, z)


class Prim:
    def __init__(self, verts, norms, uvs, faces):
        self.verts = verts
        self.norms = norms
        self.uvs = uvs
        self.faces = faces


def merge(prims):
    verts, norms, uvs, faces = [], [], [], []
    for p in prims:
        if p is None:
            continue
        base = len(verts)
        verts.extend(p.verts)
        norms.extend(p.norms)
        uvs.extend(p.uvs)
        for f in p.faces:
            faces.append(tuple(i + base for i in f))
    return Prim(verts, norms, uvs, faces)


def quads_to_faces(base, n_quads, closed=False):
    faces = []
    idx = 0
    for _ in range(n_quads):
        faces.append((base + idx, base + idx + 1, base + idx + 2, base + idx + 3))
        idx += 4
    return faces


def face_quad(p0, p1, p2, p3, n, uv0, uv1, uv2, uv3):
    """独立四边形（4 个重复顶点，平面法线）。"""
    return Prim([p0, p1, p2, p3], [n, n, n, n], [uv0, uv1, uv2, uv3], [(0, 1, 2, 3)])


def _quad_from_corners(c, n, uv_scale):
    u_axis = _sub(c[1], c[0])
    v_axis = _sub(c[3], c[0])
    ul = math.sqrt(_dot(u_axis, u_axis)) * uv_scale
    vl = math.sqrt(_dot(v_axis, v_axis)) * uv_scale
    return face_quad(c[0], c[1], c[2], c[3], n, (0.0, 0.0), (ul, 0.0), (ul, vl), (0.0, vl))


def box(cx, cy, cz, sx, sy, sz, taper=1.0, rot_x=0.0, rot_y=0.0, rot_z=0.0, uv_scale=4.0):
    """可锥台 + 可旋转的长方体（每面独立法线，硬边）。"""
    hx, hz = sx / 2.0, sz / 2.0
    tx, tz = hx * taper, hz * taper
    y0, y1 = cy - sy / 2.0, cy + sy / 2.0
    b = [(cx - hx, y0, cz - hz), (cx + hx, y0, cz - hz), (cx + hx, y0, cz + hz), (cx - hx, y0, cz + hz)]
    t = [(cx - tx, y1, cz - tz), (cx + tx, y1, cz - tz), (cx + tx, y1, cz + tz), (cx - tx, y1, cz + tz)]
    if rot_x or rot_y or rot_z:
        pivot = (cx, cy, cz)
        b = [_add(pivot, _rot(_sub(p, pivot), rot_x, rot_y, rot_z)) for p in b]
        t = [_add(pivot, _rot(_sub(p, pivot), rot_x, rot_y, rot_z)) for p in t]
    quads = [(0, 3, 2, 1), (4, 5, 6, 7), (0, 1, 5, 4), (1, 2, 6, 5), (2, 3, 7, 6), (3, 0, 4, 7)]
    prims = []
    for q in quads:
        p = [(b if k < 4 else t)[k if k < 4 else k - 4] for k in q]
        e1 = _sub(p[1], p[0])
        e2 = _sub(p[2], p[0])
        n = _norm(_cross(e1, e2))
        prims.append(_quad_from_corners(p, n, uv_scale))
    return merge(prims)


def obb(center, u, v, w, su, sv, sw, uv_scale=5.0):
    """任意朝向盒子：u/v/w 为正交单位轴，size 为各轴全长。"""
    u = _norm(u); v = _norm(v); w = _norm(w)
    hx, hy, hz = su * 0.5, sv * 0.5, sw * 0.5
    def P(a, b, c):
        return _add(center, _add(_mul(u, a * hx), _add(_mul(v, b * hy), _mul(w, c * hz))))
    # 8 corners: index = x + 2*y + 4*z
    c = [P(-1, -1, -1), P(1, -1, -1), P(1, 1, -1), P(-1, 1, -1),
         P(-1, -1, 1), P(1, -1, 1), P(1, 1, 1), P(-1, 1, 1)]
    faces_idx = [(0, 3, 2, 1, _mul(w, -1.0)), (4, 5, 6, 7, w),
                 (0, 1, 5, 4, _mul(v, -1.0)), (1, 2, 6, 5, u),
                 (2, 3, 7, 6, v), (3, 0, 4, 7, _mul(u, -1.0))]
    prims = []
    for a, b, cc, d, n in faces_idx:
        prims.append(_quad_from_corners([c[a], c[b], c[cc], c[d]], _norm(n), uv_scale))
    return merge(prims)


def cylinder(p0, p1, r0, seg=12, caps=True, r1=None, uv_scale=6.0):
    """任意方向圆台，侧面平滑法线 + 独立平面端盖。"""
    if r1 is None:
        r1 = r0
    axv = _sub(p1, p0)
    length = math.sqrt(_dot(axv, axv))
    if length < 1e-9:
        return Prim([], [], [], [])
    ax = _mul(axv, 1.0 / length)
    helper = (0.0, 1.0, 0.0) if abs(ax[1]) < 0.9 else (1.0, 0.0, 0.0)
    u = _norm(_cross(ax, helper))
    v = _cross(ax, u)
    slope = (r0 - r1) / length
    verts, norms, uvs, faces = [], [], [], []
    per0 = TAU * r0
    per1 = TAU * r1
    for i in range(seg):
        a = TAU * i / seg
        d = _add(_mul(u, math.cos(a)), _mul(v, math.sin(a)))
        n = _norm(_add(d, _mul(ax, slope)))
        verts.append(_add(p0, _mul(d, r0))); norms.append(n); uvs.append((per0 * i / seg * uv_scale, 0.0))
        verts.append(_add(p1, _mul(d, r1))); norms.append(n); uvs.append((per1 * i / seg * uv_scale, length * uv_scale))
    for i in range(seg):
        j = (i + 1) % seg
        a0, b0, a1, b1 = i * 2, j * 2, i * 2 + 1, j * 2 + 1
        faces.append((a0, a1, b1, b0))
    prims = [Prim(verts, norms, uvs, faces)]
    if caps:
        for end, (p, r, n) in enumerate(((p0, r0, _mul(ax, -1.0)), (p1, r1, ax))):
            if r <= 1e-7:
                continue
            cverts, cnorms, cuvs, cfaces = [], [], [], []
            cverts.append(p); cnorms.append(n); cuvs.append((0.0, 0.0))
            for i in range(seg):
                a = TAU * i / seg
                d = _add(_mul(u, math.cos(a)), _mul(v, math.sin(a)))
                cverts.append(_add(p, _mul(d, r)))
                cnorms.append(n)
                cuvs.append((math.cos(a) * r * uv_scale, math.sin(a) * r * uv_scale))
            for i in range(seg):
                j = (i + 1) % seg
                cfaces.append((0, 1 + i, 1 + j) if end == 0 else (0, 1 + j, 1 + i))
            prims.append(Prim(cverts, cnorms, cuvs, cfaces))
    return merge(prims)


def tube_path(points, r, seg=6, uv_scale=6.0, caps=True):
    """沿折线/曲线的平滑圆管（刹车线、货架杆、支撑杆等）。"""
    if len(points) < 2:
        return Prim([], [], [], [])
    pts = [tuple(p) for p in points]
    n = len(pts)
    tangents = []
    for i in range(n):
        if i == 0:
            t = _sub(pts[1], pts[0])
        elif i == n - 1:
            t = _sub(pts[-1], pts[-2])
        else:
            t = _sub(pts[i + 1], pts[i - 1])
        tangents.append(_norm(t))
    # 初始法线
    t0 = tangents[0]
    helper = (0.0, 1.0, 0.0) if abs(t0[1]) < 0.9 else (1.0, 0.0, 0.0)
    nrm = _norm(_cross(t0, helper))
    verts, norms, uvs, faces = [], [], [], []
    acc = 0.0
    prev_n = nrm
    for i in range(n):
        if i > 0:
            acc += math.sqrt(_dot(_sub(pts[i], pts[i - 1]), _sub(pts[i], pts[i - 1])))
            # 平行输运：把上一法线投影到当前切平面的垂直面
            t = tangents[i]
            prev_n = _sub(prev_n, _mul(t, _dot(prev_n, t)))
            if math.sqrt(_dot(prev_n, prev_n)) < 1e-6:
                helper = (0.0, 1.0, 0.0) if abs(t[1]) < 0.9 else (1.0, 0.0, 0.0)
                prev_n = _cross(t, helper)
            prev_n = _norm(prev_n)
        t = tangents[i]
        b = _norm(_cross(t, prev_n))
        for k in range(seg):
            a = TAU * k / seg
            d = _add(_mul(prev_n, math.cos(a)), _mul(b, math.sin(a)))
            verts.append(_add(pts[i], _mul(d, r)))
            norms.append(d)
            uvs.append((TAU * r * k / seg * uv_scale, acc * uv_scale))
    for i in range(n - 1):
        for k in range(seg):
            k2 = (k + 1) % seg
            faces.append((i * seg + k, i * seg + k2, (i + 1) * seg + k2, (i + 1) * seg + k))
    prims = [Prim(verts, norms, uvs, faces)]
    if caps:
        for idx, sgn in ((0, -1.0), (n - 1, 1.0)):
            t = tangents[idx]
            p = pts[idx]
            center = len(verts)
            # 独立端盖
            cv, cn, cuv, cf = [p], [_mul(t, sgn)], [(0.0, 0.0)], []
            # 用端环近似
            ring = []
            for k in range(seg):
                a = TAU * k / seg
                d = _add(_mul(prev_n, math.cos(a)), _mul(_norm(_cross(t, prev_n)), math.sin(a)))
                # 用真实顶点位置（第 idx 环）
                ring.append(_add(p, _mul(d, r)))
                cv.append(ring[-1]); cn.append(_mul(t, sgn)); cuv.append((k / seg, 0.0))
            for k in range(seg):
                k2 = (k + 1) % seg
                cf.append((0, 1 + k, 1 + k2) if sgn > 0 else (0, 1 + k2, 1 + k))
            prims.append(Prim(cv, cn, cuv, cf))
    return merge(prims)


def helix(p0, p1, coil_r, turns, tube_r, samples_per_turn=8, tube_seg=5, uv_scale=8.0):
    """螺旋弹簧（减震）。"""
    axv = _sub(p1, p0)
    L = math.sqrt(_dot(axv, axv))
    ax = _mul(axv, 1.0 / L)
    helper = (0.0, 1.0, 0.0) if abs(ax[1]) < 0.9 else (1.0, 0.0, 0.0)
    u = _norm(_cross(ax, helper))
    v = _cross(ax, u)
    n = int(turns * samples_per_turn)
    pts = []
    for i in range(n + 1):
        t = i / n
        ang = TAU * turns * t
        rad = _add(_mul(u, math.cos(ang) * coil_r), _mul(v, math.sin(ang) * coil_r))
        pts.append(_add(_add(p0, _mul(ax, L * t)), rad))
    return tube_path(pts, tube_r, seg=tube_seg, uv_scale=uv_scale, caps=True)


def torus_axis(center, axis, R, r, seg=28, tube_seg=8, uv_scale=6.0):
    """绕任意轴的圆环（大灯镀铬圈、握把环、轮毂装饰环等）。"""
    ax = _norm(axis)
    helper = (0.0, 1.0, 0.0) if abs(ax[1]) < 0.9 else (1.0, 0.0, 0.0)
    u = _norm(_cross(ax, helper))
    v = _cross(ax, u)
    verts, norms, uvs, faces = [], [], [], []
    for i in range(seg):
        th = TAU * i / seg
        rd = _add(_mul(u, math.cos(th)), _mul(v, math.sin(th)))
        cl = _add(center, _mul(rd, R))
        for j in range(tube_seg):
            ph = TAU * j / tube_seg
            n = _add(_mul(rd, math.cos(ph)), _mul(ax, math.sin(ph)))
            verts.append(_add(cl, _mul(n, r)))
            norms.append(_norm(n))
            uvs.append((TAU * R * i / seg * uv_scale, TAU * r * j / tube_seg * uv_scale))
    for i in range(seg):
        i2 = (i + 1) % seg
        for j in range(tube_seg):
            j2 = (j + 1) % tube_seg
            faces.append((i * tube_seg + j, i * tube_seg + j2, i2 * tube_seg + j2, i2 * tube_seg + j))
    return Prim(verts, norms, uvs, faces)


def ellipsoid(cx, cy, cz, rx, ry, rz, seg=16, rings=10, rot_x=0.0, rot_y=0.0, rot_z=0.0, uv_scale=5.0):
    """椭球（平滑法线，可按欧拉角旋转）。"""
    verts, norms, uvs, faces = [], [], [], []
    def emit(x, y, z, nx, ny, nz, u, v):
        p = (x, y, z)
        n = _norm((nx, ny, nz))
        if rot_x or rot_y or rot_z:
            p = _add((cx, cy, cz), _rot(_sub(p, (cx, cy, cz)), rot_x, rot_y, rot_z))
            n = _norm(_rot(n, rot_x, rot_y, rot_z))
        verts.append(p); norms.append(n); uvs.append((u, v))
    rm = (rx + ry + rz) / 3.0
    # 顶点
    emit(cx, cy + ry, cz, 0.0, 1.0, 0.0, 0.0, 0.0)
    for r in range(1, rings):
        phi = math.pi * r / rings
        sp, cp = math.sin(phi), math.cos(phi)
        for s in range(seg):
            th = TAU * s / seg
            x, y, z = rx * sp * math.cos(th), ry * cp, rz * sp * math.sin(th)
            n = _norm((x / (rx * rx), y / (ry * ry), z / (rz * rz)))
            emit(cx + x, cy + y, cz + z, n[0], n[1], n[2],
                 TAU * rm * sp * s / seg * uv_scale, math.pi * rm * r / rings * uv_scale)
    bottom = len(verts)
    emit(cx, cy - ry, cz, 0.0, -1.0, 0.0, 0.0, math.pi * rm * uv_scale)
    for s in range(seg):
        s2 = (s + 1) % seg
        faces.append((0, 1 + s2, 1 + s))
    for r in range(0, rings - 2):
        a = 1 + r * seg
        b = 1 + (r + 1) * seg
        for s in range(seg):
            s2 = (s + 1) % seg
            faces.append((a + s, a + s2, b + s2, b + s))
    base_last = 1 + (rings - 2) * seg
    for s in range(seg):
        s2 = (s + 1) % seg
        faces.append((base_last + s, base_last + s2, bottom))
    return Prim(verts, norms, uvs, faces)


def loft_z(sections, seg=22, cap=True, uv_scale=4.0, cx=0.0):
    """沿 Z 轴放样的椭圆截面光滑壳体。sections: [(z, cy, rx, ry), ...]"""
    n = len(sections)
    per = [TAU * math.sqrt((s[2] * s[2] + s[3] * s[3]) * 0.5) for s in sections]
    vcoord = [0.0]
    for i in range(1, n):
        dz = sections[i][0] - sections[i - 1][0]
        dcy = sections[i][1] - sections[i - 1][1]
        vcoord.append(vcoord[-1] + math.sqrt(dz * dz + dcy * dcy))
    verts, norms, uvs, faces = [], [], [], []
    for i, (z, cy, rx, ry) in enumerate(sections):
        i0, i1 = max(0, i - 1), min(n - 1, i + 1)
        k = max(1, i1 - i0)
        dz = (sections[i1][0] - sections[i0][0]) / k
        dcy = (sections[i1][1] - sections[i0][1]) / k
        drx = (sections[i1][2] - sections[i0][2]) / k
        dry = (sections[i1][3] - sections[i0][3]) / k
        if abs(dz) < 1e-5:
            dz = 1e-5
        for s in range(seg):
            th = TAU * s / seg
            ct, st = math.cos(th), math.sin(th)
            p = (cx + rx * ct, cy + ry * st, z)
            t_th = (-rx * st, ry * ct, 0.0)
            t_i = (drx * ct, dcy + dry * st, dz)
            nn = _norm(_cross(t_th, t_i))
            verts.append(p); norms.append(nn)
            uvs.append((per[i] * s / seg * uv_scale, vcoord[i] * uv_scale))
    for i in range(n - 1):
        for s in range(seg):
            s2 = (s + 1) % seg
            faces.append((i * seg + s, i * seg + s2, (i + 1) * seg + s2, (i + 1) * seg + s))
    prims = [Prim(verts, norms, uvs, faces)]
    if cap:
        for idx, nrm in ((0, (0.0, 0.0, -1.0)), (n - 1, (0.0, 0.0, 1.0))):
            z, cy, rx, ry = sections[idx]
            cv, cn, cuv, cf = [(cx, cy, z)], [nrm], [(0.0, 0.0)], []
            for s in range(seg):
                th = TAU * s / seg
                ct, st = math.cos(th), math.sin(th)
                cv.append((cx + rx * ct, cy + ry * st, z)); cn.append(nrm)
                cuv.append((ct * rx * uv_scale, st * ry * uv_scale))
            for s in range(seg):
                s2 = (s + 1) % seg
                cf.append((0, 1 + s, 1 + s2) if idx == n - 1 else (0, 1 + s2, 1 + s))
            prims.append(Prim(cv, cn, cuv, cf))
    return merge(prims)


def loft_y(sections, seg=22, cap=True, uv_scale=4.0):
    """沿 Y 轴放样的椭圆截面光滑壳体。sections: [(y, cx, cz, rx, rz), ...]"""
    n = len(sections)
    per = [TAU * math.sqrt((s[3] * s[3] + s[4] * s[4]) * 0.5) for s in sections]
    vcoord = [0.0]
    for i in range(1, n):
        dy = sections[i][0] - sections[i - 1][0]
        dcz = sections[i][2] - sections[i - 1][2]
        vcoord.append(vcoord[-1] + math.sqrt(dy * dy + dcz * dcz))
    verts, norms, uvs, faces = [], [], [], []
    for i, (y, cx, cz, rx, rz) in enumerate(sections):
        i0, i1 = max(0, i - 1), min(n - 1, i + 1)
        k = max(1, i1 - i0)
        dy = (sections[i1][0] - sections[i0][0]) / k
        dcx = (sections[i1][1] - sections[i0][1]) / k
        dcz = (sections[i1][2] - sections[i0][2]) / k
        drx = (sections[i1][3] - sections[i0][3]) / k
        drz = (sections[i1][4] - sections[i0][4]) / k
        if abs(dy) < 1e-5:
            dy = 1e-5
        for s in range(seg):
            th = TAU * s / seg
            ct, st = math.cos(th), math.sin(th)
            p = (cx + rx * ct, y, cz + rz * st)
            t_th = (-rx * st, 0.0, rz * ct)
            t_i = (dcx + drx * ct, dy, dcz + drz * st)
            nn = _norm(_cross(t_i, t_th))
            verts.append(p); norms.append(nn)
            uvs.append((per[i] * s / seg * uv_scale, vcoord[i] * uv_scale))
    for i in range(n - 1):
        for s in range(seg):
            s2 = (s + 1) % seg
            faces.append((i * seg + s, i * seg + s2, (i + 1) * seg + s2, (i + 1) * seg + s))
    prims = [Prim(verts, norms, uvs, faces)]
    if cap:
        for idx, nrm in ((0, (0.0, -1.0, 0.0)), (n - 1, (0.0, 1.0, 0.0))):
            y, cx, cz, rx, rz = sections[idx]
            cv, cn, cuv, cf = [(cx, y, cz)], [nrm], [(0.0, 0.0)], []
            for s in range(seg):
                th = TAU * s / seg
                ct, st = math.cos(th), math.sin(th)
                cv.append((cx + rx * ct, y, cz + rz * st)); cn.append(nrm)
                cuv.append((ct * rx * uv_scale, st * rz * uv_scale))
            for s in range(seg):
                s2 = (s + 1) % seg
                cf.append((0, 1 + s2, 1 + s) if idx == n - 1 else (0, 1 + s, 1 + s2))
            prims.append(Prim(cv, cn, cuv, cf))
    return merge(prims)


def _super_xy(ct, st, rx, ry, power):
    """超椭圆截面坐标：power=2 即普通椭圆，power 越大越接近矩形（现代电动车的硬朗板面）。"""
    e = 2.0 / power
    return (math.copysign(abs(ct) ** e, ct) * rx, math.copysign(abs(st) ** e, st) * ry)


def loft_z_super(sections, seg=24, power=3.2, cap=True, uv_scale=4.0, cx=0.0):
    """沿 Z 轴放样的超椭圆截面壳体（方正板件）。sections: [(z, cy, rx, ry), ...]"""
    n = len(sections)
    per = [TAU * math.sqrt((s[2] * s[2] + s[3] * s[3]) * 0.5) for s in sections]
    vcoord = [0.0]
    for i in range(1, n):
        dz = sections[i][0] - sections[i - 1][0]
        dcy = sections[i][1] - sections[i - 1][1]
        vcoord.append(vcoord[-1] + math.sqrt(dz * dz + dcy * dcy))

    def pt(ii, ss):
        z, cy, rx, ry = sections[ii]
        th = TAU * (ss % seg) / seg
        qx, qy = _super_xy(math.cos(th), math.sin(th), rx, ry, power)
        return (cx + qx, cy + qy, z), qx, qy

    verts, norms, uvs, faces = [], [], [], []
    for i in range(n):
        for s in range(seg):
            p, qx, qy = pt(i, s)
            ps = _sub(pt(i, s + 1)[0], pt(i, s - 1)[0])
            pi = _sub(pt(min(i + 1, n - 1), s)[0], pt(max(i - 1, 0), s)[0])
            nn = _norm(_cross(ps, pi))
            if _dot(nn, (qx, qy, 0.0)) < 0.0:
                nn = _mul(nn, -1.0)
            verts.append(p); norms.append(nn)
            uvs.append((per[i] * s / seg * uv_scale, vcoord[i] * uv_scale))
    for i in range(n - 1):
        for s in range(seg):
            s2 = (s + 1) % seg
            faces.append((i * seg + s, i * seg + s2, (i + 1) * seg + s2, (i + 1) * seg + s))
    prims = [Prim(verts, norms, uvs, faces)]
    if cap:
        for idx, nrm in ((0, (0.0, 0.0, -1.0)), (n - 1, (0.0, 0.0, 1.0))):
            z, cy, rx, ry = sections[idx]
            cv, cn, cuv, cf = [(cx, cy, z)], [nrm], [(0.0, 0.0)], []
            for s in range(seg):
                th = TAU * s / seg
                qx, qy = _super_xy(math.cos(th), math.sin(th), rx, ry, power)
                cv.append((cx + qx, cy + qy, z)); cn.append(nrm)
                cuv.append((qx * uv_scale, qy * uv_scale))
            for s in range(seg):
                s2 = (s + 1) % seg
                cf.append((0, 1 + s, 1 + s2) if idx == n - 1 else (0, 1 + s2, 1 + s))
            prims.append(Prim(cv, cn, cuv, cf))
    return merge(prims)


def loft_y_super(sections, seg=24, power=3.2, cap=True, uv_scale=4.0):
    """沿 Y 轴放样的超椭圆截面壳体。sections: [(y, cx, cz, rx, rz), ...]"""
    n = len(sections)
    per = [TAU * math.sqrt((s[3] * s[3] + s[4] * s[4]) * 0.5) for s in sections]
    vcoord = [0.0]
    for i in range(1, n):
        dy = sections[i][0] - sections[i - 1][0]
        dcz = sections[i][2] - sections[i - 1][2]
        vcoord.append(vcoord[-1] + math.sqrt(dy * dy + dcz * dcz))

    def pt(ii, ss):
        y, cx_, cz, rx, rz = sections[ii]
        th = TAU * (ss % seg) / seg
        qx, qz = _super_xy(math.cos(th), math.sin(th), rx, rz, power)
        return (cx_ + qx, y, cz + qz), qx, qz

    verts, norms, uvs, faces = [], [], [], []
    for i in range(n):
        for s in range(seg):
            p, qx, qz = pt(i, s)
            ps = _sub(pt(i, s + 1)[0], pt(i, s - 1)[0])
            pi = _sub(pt(min(i + 1, n - 1), s)[0], pt(max(i - 1, 0), s)[0])
            nn = _norm(_cross(pi, ps))
            if _dot(nn, (qx, 0.0, qz)) < 0.0:
                nn = _mul(nn, -1.0)
            verts.append(p); norms.append(nn)
            uvs.append((per[i] * s / seg * uv_scale, vcoord[i] * uv_scale))
    for i in range(n - 1):
        for s in range(seg):
            s2 = (s + 1) % seg
            faces.append((i * seg + s, i * seg + s2, (i + 1) * seg + s2, (i + 1) * seg + s))
    prims = [Prim(verts, norms, uvs, faces)]
    if cap:
        for idx, nrm in ((0, (0.0, -1.0, 0.0)), (n - 1, (0.0, 1.0, 0.0))):
            y, cx_, cz, rx, rz = sections[idx]
            cv, cn, cuv, cf = [(cx_, y, cz)], [nrm], [(0.0, 0.0)], []
            for s in range(seg):
                th = TAU * s / seg
                qx, qz = _super_xy(math.cos(th), math.sin(th), rx, rz, power)
                cv.append((cx_ + qx, y, cz + qz)); cn.append(nrm)
                cuv.append((qx * uv_scale, qz * uv_scale))
            for s in range(seg):
                s2 = (s + 1) % seg
                cf.append((0, 1 + s2, 1 + s) if idx == n - 1 else (0, 1 + s, 1 + s2))
            prims.append(Prim(cv, cn, cuv, cf))
    return merge(prims)


def ellipse_profile(width, thick, m=12):
    """绕 X 轴旋转体截面（轮胎/轮辋滚筒）：(x, radial_offset) 椭圆。"""
    return [(width * 0.5 * math.sin(TAU * j / m), thick * 0.5 * math.cos(TAU * j / m)) for j in range(m)]


def rounded_rect_profile(width, thick, chamfer=0.004):
    """薄壳截面（挡泥板）：(x, radial_offset) 倒角矩形，凸轮廓。"""
    hw, ht, c = width * 0.5, thick * 0.5, min(chamfer, width * 0.3, thick * 0.45)
    return [
        (-hw + c, -ht), (hw - c, -ht),
        (hw, -ht + c), (hw, ht - c),
        (hw - c, ht), (-hw + c, ht),
        (-hw, ht - c), (-hw, -ht + c),
    ]


def sweep_x(profile, center, Rbase, th0, th1, seg, closed_arc=True, uv_scale=4.0, cap_ends=True):
    """绕 X 轴扫掠截面（轮胎/轮辋/挡泥板/轮毂电机）。θ=0 指向 +Y，+90° 指向 +Z（车头）。"""
    cx, cy, cz = center
    m = len(profile)
    rings = seg if closed_arc else seg + 1
    # 截面周长
    pv = [0.0]
    for j in range(1, m + 1):
        a = profile[(j - 1) % m]
        b = profile[j % m]
        pv.append(pv[-1] + math.sqrt((a[0] - b[0]) ** 2 + (a[1] - b[1]) ** 2))
    ptotal = pv[-1]

    def point(i, j):
        idx = i % seg if closed_arc else min(i, seg)
        th = th0 + (th1 - th0) * idx / seg
        px, off = profile[j % m]
        rr = Rbase + off
        return (cx + px, cy + rr * math.cos(th), cz + rr * math.sin(th))

    def theta_at(i):
        idx = i % seg if closed_arc else min(max(i, 0), seg)
        return th0 + (th1 - th0) * idx / seg

    verts, norms, uvs, faces = [], [], [], []
    for i in range(rings):
        th = theta_at(i)
        for j in range(m):
            p = point(i, j)
            jp = point(i, j + 1)
            jm = point(i, j - 1)
            dp = _sub(jp, jm)
            if closed_arc:
                ip = point(i + 1, j)
                im = point(i - 1, j)
            else:
                ip = point(i + 1, j)
                im = point(i - 1, j)
            dth = _sub(ip, im)
            n = _norm(_cross(dp, dth))
            px, off = profile[j]
            guess = (px, math.cos(th) * off, math.sin(th) * off)
            if _dot(n, guess) < 0.0:
                n = _mul(n, -1.0)
            verts.append(p); norms.append(n)
            uvs.append((Rbase * (th - th0) * uv_scale, pv[j] * uv_scale))
    ring_pairs = seg if closed_arc else seg
    for i in range(ring_pairs):
        i2 = (i + 1) % rings if closed_arc else i + 1
        for j in range(m):
            j2 = (j + 1) % m
            faces.append((i * m + j, i * m + j2, i2 * m + j2, i2 * m + j))
    prims = [Prim(verts, norms, uvs, faces)]
    if cap_ends and not closed_arc:
        for i_end, sgn in ((0, -1.0), (rings - 1, 1.0)):
            th = theta_at(i_end)
            nrm = _mul((0.0, -math.sin(th), math.cos(th)), sgn)
            cverts = [(cx, cy + Rbase * math.cos(th), cz + Rbase * math.sin(th))]
            cnorms = [nrm]; cuvs = [(0.0, 0.0)]; cfaces = []
            for j in range(m):
                cverts.append(point(i_end, j)); cnorms.append(nrm); cuvs.append((0.0, 0.0))
            for j in range(m):
                j2 = (j + 1) % m
                cfaces.append((0, 1 + j, 1 + j2) if sgn > 0 else (0, 1 + j2, 1 + j))
            prims.append(Prim(cverts, cnorms, cuvs, cfaces))
    return merge(prims)


def disc_x(x0, x1, cy, cz, r_in, r_out_fn, seg=28, uv_scale=6.0):
    """沿 X 轴的环形薄盘（刹车盘/电机盖），支持波浪外缘；每面独立法线。"""
    prims = []
    def ro(a):
        return r_out_fn(a) if callable(r_out_fn) else r_out_fn
    for i in range(seg):
        a0 = TAU * i / seg
        a1 = TAU * (i + 1) / seg
        r0o, r1o = ro(a0), ro(a1)
        r0i, r1i = r_in, r_in
        def P(x, a, r):
            return (x, cy + r * math.cos(a), cz + r * math.sin(a))
        # +X 面
        p = [P(x1, a0, r0i), P(x1, a1, r1i), P(x1, a1, r1o), P(x1, a0, r0o)]
        prims.append(_quad_from_corners(p, (1.0, 0.0, 0.0), uv_scale))
        # -X 面
        p = [P(x0, a0, r0i), P(x0, a0, r0o), P(x0, a1, r1o), P(x0, a1, r1i)]
        prims.append(_quad_from_corners(p, (-1.0, 0.0, 0.0), uv_scale))
        # 外缘
        am = 0.5 * (a0 + a1)
        n_outer = _norm((0.0, math.cos(am), math.sin(am)))
        p = [P(x0, a0, r0o), P(x1, a0, r0o), P(x1, a1, r1o), P(x0, a1, r1o)]
        prims.append(_quad_from_corners(p, n_outer, uv_scale))
        # 内缘
        n_inner = _mul(n_outer, -1.0)
        p = [P(x0, a0, r0i), P(x0, a1, r1i), P(x1, a1, r1i), P(x1, a0, r0i)]
        prims.append(_quad_from_corners(p, n_inner, uv_scale))
    return merge(prims)


def plate_face(cx, cy, cz, w, h):
    """后牌照正面（法线 -Z，从车后看文字正向）：u 从 +X→-X，v 从下→上。"""
    xr, xl = cx + w * 0.5, cx - w * 0.5
    yb, yt = cy - h * 0.5, cy + h * 0.5
    v = [(xr, yb, cz), (xl, yb, cz), (xl, yt, cz), (xr, yt, cz)]
    n = [(0.0, 0.0, -1.0)] * 4
    uv = [(0.0, 0.0), (1.0, 0.0), (1.0, 1.0), (0.0, 1.0)]
    # 从车后看：屏幕右侧是 -X，屏幕上方是 +Y
    return Prim(v, n, uv, [(0, 1, 2, 3)])


# ---------------------------------------------------------------------------
# 部件装配
# ---------------------------------------------------------------------------
def build_parts():
    parts = {}

    def add(name, prims):
        parts[name] = merge(prims)

    # ---------------- 后视镜 / 自行车架 / 转向系统共用尺寸 ----------------
    SX = 1.0  # 右

    # ============================ EB_Body（车漆） ============================
    # V3（2026-12-19）：按真实新国标踏板电鸡（九号 N/MZ 系、小牛 GOVA）重做体块——
    # 方正板件（超椭圆截面 power 3~5）代替圆滚滚的蛋形；前围是前倾的盾形板；踏板是扁平方盒；
    # 座桶是梯形大方板；大灯改为嵌在前围上的横向圆角矩形灯组。
    body = []
    # 座桶/电池仓后段：方正大侧板（尾→前收窄）
    body.append(loft_z_super([
        (-0.812, 0.560, 0.128, 0.060),
        (-0.806, 0.574, 0.145, 0.092),
        (-0.792, 0.588, 0.153, 0.118),
        (-0.772, 0.598, 0.156, 0.136),
        (-0.740, 0.604, 0.158, 0.144),
        (-0.680, 0.606, 0.158, 0.149),
        (-0.600, 0.606, 0.158, 0.150),
        (-0.420, 0.600, 0.158, 0.148),
        (-0.290, 0.590, 0.156, 0.146),
        (-0.200, 0.562, 0.148, 0.132),
        (-0.120, 0.522, 0.134, 0.110),
        (-0.050, 0.490, 0.112, 0.080),
    ], seg=40, power=4.0, uv_scale=2.2))
    # 踏板主梁（扁平方盒，带轻微圆角；前后收窄衔接前围/座桶）
    body.append(loft_z_super([
        (-0.245, 0.282, 0.120, 0.040),
        (-0.195, 0.282, 0.146, 0.045),
        (-0.060, 0.282, 0.152, 0.045),
        (0.120, 0.282, 0.152, 0.045),
        (0.280, 0.284, 0.148, 0.045),
        (0.380, 0.290, 0.132, 0.046),
        (0.440, 0.305, 0.105, 0.050),
        (0.480, 0.330, 0.080, 0.055),
    ], seg=24, power=5.0, uv_scale=2.2))
    # 前围板（盾形，整块前倾：底部略靠前、顶部回收；方正截面带倒圆）
    body.append(loft_y_super([
        (0.300, 0.0, 0.470, 0.100, 0.044),
        (0.370, 0.0, 0.482, 0.136, 0.048),
        (0.490, 0.0, 0.492, 0.156, 0.056),
        (0.630, 0.0, 0.490, 0.168, 0.058),
        (0.760, 0.0, 0.476, 0.166, 0.054),
        (0.870, 0.0, 0.458, 0.160, 0.050),
        (0.945, 0.0, 0.442, 0.148, 0.044),
        (0.985, 0.0, 0.432, 0.126, 0.036),
    ], seg=36, power=3.8, uv_scale=2.2))
    # 前围中脊（细长圆角棱线，正面光影层次）
    body.append(loft_y_super([
        (0.400, 0.0, 0.530, 0.022, 0.010),
        (0.520, 0.0, 0.548, 0.032, 0.010),
        (0.680, 0.0, 0.548, 0.034, 0.010),
        (0.790, 0.0, 0.530, 0.026, 0.009),
        (0.855, 0.0, 0.508, 0.014, 0.007),
    ], seg=14, power=2.4, uv_scale=2.2))
    # 后侧腰线装饰板（扁平长条，不再是椭圆鼓包）
    for sx in (-1.0, 1.0):
        body.append(box(sx * 0.155, 0.630, -0.480, 0.008, 0.026, 0.340, taper=1.0,
                        rot_x=0.0, uv_scale=2.2))
    add("EB_Body", body)

    # ============================ EB_Seat（坐垫） ============================
    seat = [
        loft_z_super([
            (-0.490, 0.778, 0.052, 0.014),
            (-0.468, 0.788, 0.104, 0.032),
            (-0.380, 0.794, 0.140, 0.042),
            (-0.230, 0.792, 0.146, 0.046),
            (-0.100, 0.784, 0.134, 0.042),
            (0.010, 0.772, 0.108, 0.036),
            (0.075, 0.758, 0.070, 0.025),
            (0.105, 0.746, 0.030, 0.012),
        ], seg=32, power=3.8, uv_scale=3.0),
        # 乘员扶手带（横跨坐垫）
        box(0.0, 0.8395, -0.300, 0.286, 0.005, 0.024, taper=0.98, uv_scale=6.0),
    ]
    add("EB_Seat", seat)

    # ============================ EB_Dark（塑料/橡胶/内衬） ============================
    dark = []
    # 腿挡内侧软垫（方正，贴在前围板背面）
    dark.append(loft_y_super([
        (0.395, 0.0, 0.424, 0.082, 0.016),
        (0.500, 0.0, 0.426, 0.110, 0.018),
        (0.625, 0.0, 0.422, 0.124, 0.018),
        (0.750, 0.0, 0.412, 0.118, 0.017),
        (0.835, 0.0, 0.404, 0.092, 0.016),
    ], seg=22, power=4.0, uv_scale=4.0))
    for rx_ in (-0.060, 0.0, 0.060):
        dark.append(box(rx_, 0.612, 0.4065, 0.012, 0.300, 0.010, taper=0.9, uv_scale=6.0))
    # 脚踏橡胶垫 + 纵向防滑筋
    dark.append(loft_z_super([
        (-0.205, 0.330, 0.090, 0.007),
        (-0.155, 0.332, 0.130, 0.008),
        (0.000, 0.333, 0.134, 0.008),
        (0.260, 0.334, 0.134, 0.008),
        (0.335, 0.336, 0.118, 0.007),
        (0.372, 0.342, 0.085, 0.006),
    ], seg=22, power=5.0, uv_scale=4.0))
    for k in range(-3, 4):
        dark.append(box(k * 0.034, 0.3425, 0.080, 0.012, 0.005, 0.500, taper=1.0, uv_scale=6.0))
    # 座垫下方深色托架（填补座垫与座桶之间空隙）
    dark.append(loft_z_super([
        (-0.422, 0.752, 0.084, 0.020),
        (-0.290, 0.754, 0.126, 0.024),
        (-0.120, 0.748, 0.126, 0.028),
        (0.000, 0.736, 0.100, 0.030),
        (0.085, 0.724, 0.058, 0.022),
    ], seg=22, power=4.2, uv_scale=3.5))
    # 座垫前方电池仓立板（黑色大平面，电鸡特征件）
    dark.append(loft_z_super([
        (-0.205, 0.520, 0.100, 0.095),
        (-0.190, 0.530, 0.138, 0.140),
        (-0.150, 0.535, 0.146, 0.156),
        (-0.085, 0.520, 0.142, 0.150),
        (-0.035, 0.498, 0.120, 0.116),
    ], seg=24, power=4.6, uv_scale=3.2))
    # 踏板两侧下护条（深色、前后收尖，外凸一点形成分层）
    for sx in (-1.0, 1.0):
        dark.append(loft_z_super([
            (-0.230, 0.284, 0.010, 0.020),
            (-0.170, 0.276, 0.014, 0.034),
            (-0.020, 0.274, 0.014, 0.036),
            (0.220, 0.274, 0.014, 0.036),
            (0.350, 0.280, 0.012, 0.030),
            (0.420, 0.296, 0.006, 0.016),
        ], seg=10, power=3.0, uv_scale=5.0, cx=sx * 0.154))
    # 充电口盖（右侧，小盖板 + 缝隙线）
    dark.append(ellipsoid(0.158, 0.585, -0.310, 0.006, 0.026, 0.038, seg=14, rings=8, uv_scale=5.0))
    dark.append(box(0.162, 0.585, -0.290, 0.005, 0.036, 0.003, uv_scale=6.0))
    # 后挡泥板（黑色大弧壳，抱车尾轮；替代原先的车漆后挡泥）
    dark.append(sweep_x(rounded_rect_profile(0.136, 0.012, 0.004), (0.0, AXLE_Y, REAR_Z), 0.254,
                        math.radians(58), math.radians(-212), seg=34, closed_arc=False, uv_scale=4.0))
    # 尾灯座 + 牌照框 + 后挡泥软帘
    dark.append(loft_z_super([
        (-0.788, 0.660, 0.076, 0.020),
        (-0.800, 0.660, 0.082, 0.024),
        (-0.812, 0.660, 0.074, 0.018),
    ], seg=20, power=3.4, uv_scale=5.0))
    dark.append(box(0.0, 0.548, -0.812, 0.204, 0.125, 0.012, taper=0.96, uv_scale=5.0))
    dark.append(box(0.0, 0.452, -0.846, 0.170, 0.120, 0.012, taper=0.92, rot_x=-14.0, uv_scale=5.0))
    dark.append(box(0.0, 0.628, -0.806, 0.164, 0.014, 0.026, uv_scale=5.0))
    # 后转向灯灯座
    for sx in (-1.0, 1.0):
        dark.append(ellipsoid(sx * 0.104, 0.650, -0.762, 0.021, 0.015, 0.026, seg=12, rings=6, uv_scale=5.0))
    # 左侧链条/传动护罩
    dark.append(loft_z_super([
        (-0.500, 0.268, 0.010, 0.042),
        (-0.455, 0.266, 0.017, 0.058),
        (-0.290, 0.260, 0.018, 0.056),
        (-0.180, 0.266, 0.014, 0.036),
        (-0.150, 0.270, 0.008, 0.020),
    ], seg=12, power=3.0, uv_scale=4.0, cx=-0.118))
    # 后货架胶套（前后两根横杆中段）
    for zz in (-0.72, -0.54):
        dark.append(cylinder((-0.085, 0.842 + (zz + 0.815) * 0.048, zz), (0.085, 0.842 + (zz + 0.815) * 0.048, zz),
                             0.0125, seg=10, uv_scale=8.0))
    add("EB_Dark", dark)

    # ============================ EB_Metal（金属） ============================
    metal = []
    # 后货架主轨 + 横杆 + 支撑
    for sx in (-1.0, 1.0):
        metal.append(tube_path([(sx * 0.135, 0.822, -0.815), (sx * 0.138, 0.832, -0.62),
                                (sx * 0.141, 0.842, -0.405)], 0.011, seg=10, uv_scale=8.0))
        metal.append(cylinder((sx * 0.132, 0.822, -0.760), (sx * 0.112, 0.520, -0.610), 0.010, seg=10, uv_scale=8.0))
        metal.append(cylinder((sx * 0.138, 0.838, -0.435), (sx * 0.116, 0.640, -0.420), 0.009, seg=8, uv_scale=8.0))
    for zz in (-0.805, -0.720, -0.630, -0.540, -0.450):
        yy = 0.832 + (zz + 0.62) * 0.048
        metal.append(cylinder((-0.137, yy, zz), (0.137, yy, zz), 0.009, seg=10, uv_scale=8.0))
    # 双筒减震：下筒 + 活塞杆 + 螺旋弹簧 + 端盖
    for sx in (-1.0, 1.0):
        low = (sx * 0.106, 0.330, -0.575)
        up = (sx * 0.098, 0.672, -0.455)
        axv = _sub(up, low)
        L = math.sqrt(_dot(axv, axv))
        ax = _mul(axv, 1.0 / L)
        metal.append(cylinder(low, up, 0.0095, seg=12, uv_scale=8.0))
        metal.append(cylinder(low, _add(low, _mul(ax, L * 0.40)), 0.021, seg=14, r1=0.022, uv_scale=8.0))
        metal.append(cylinder(low, _add(low, _mul(ax, 0.040)), 0.026, seg=14, uv_scale=8.0))
        metal.append(cylinder(_add(low, _mul(ax, L * 0.86)), up, 0.026, seg=14, uv_scale=8.0))
        s0 = _add(low, _mul(ax, L * 0.26))
        s1 = _add(low, _mul(ax, L * 0.86))
        metal.append(helix(s0, s1, 0.029, 5.0, 0.0055, samples_per_turn=8, tube_seg=5, uv_scale=8.0))
        # 上下安装耳
        for pt in (low, up):
            metal.append(cylinder((pt[0] - 0.020, pt[1], pt[2]), (pt[0] + 0.020, pt[1], pt[2]), 0.018, seg=10, uv_scale=8.0))
    # 后平叉（双梁 + 轴座 + 横撑）
    for sx in (-1.0, 1.0):
        metal.append(cylinder((sx * 0.082, 0.292, -0.300), (sx * 0.096, 0.246, -0.592), 0.019, seg=12, r1=0.017, uv_scale=8.0))
        metal.append(box(sx * 0.099, 0.240, -0.600, 0.020, 0.072, 0.052, taper=0.86, uv_scale=6.0))
    metal.append(cylinder((-0.084, 0.290, -0.320), (0.084, 0.290, -0.320), 0.015, seg=10, uv_scale=8.0))
    # 后乘员脚踏
    for sx in (-1.0, 1.0):
        metal.append(cylinder((sx * 0.145, 0.362, -0.205), (sx * 0.175, 0.362, -0.205), 0.010, seg=8, uv_scale=8.0))
        metal.append(cylinder((sx * 0.170, 0.362, -0.205), (sx * 0.228, 0.362, -0.205), 0.016, seg=12, uv_scale=8.0))
    # 侧撑（收起）
    metal.append(tube_path([(-0.112, 0.294, -0.085), (-0.140, 0.250, -0.240), (-0.168, 0.200, -0.400)],
                           0.0105, seg=8, uv_scale=8.0))
    metal.append(box(-0.170, 0.190, -0.432, 0.032, 0.014, 0.090, rot_x=-22.0, uv_scale=6.0))
    metal.append(cylinder((-0.128, 0.294, -0.085), (-0.096, 0.294, -0.085), 0.017, seg=10, uv_scale=8.0))
    # 踏板镀铬饰条 + 侧围腰线
    for sx in (-1.0, 1.0):
        metal.append(cylinder((sx * 0.136, 0.332, -0.150), (sx * 0.136, 0.332, 0.310), 0.0055, seg=8, uv_scale=10.0))
        metal.append(tube_path([(sx * 0.151, 0.520, -0.210), (sx * 0.161, 0.552, -0.360),
                                (sx * 0.159, 0.590, -0.540)], 0.0042, seg=6, uv_scale=10.0))
    add("EB_Metal", metal)

    # ============================ EB_LightRear（尾灯组） ============================
    lights_r = [
        loft_z_super([
            (-0.822, 0.660, 0.052, 0.012),
            (-0.814, 0.660, 0.066, 0.017),
            (-0.804, 0.660, 0.060, 0.014),
        ], seg=22, power=3.2, uv_scale=4.0),
    ]
    for sx in (-1.0, 1.0):
        lights_r.append(ellipsoid(sx * 0.114, 0.650, -0.776, 0.014, 0.009, 0.010, seg=10, rings=5, uv_scale=4.0))
    add("EB_LightRear", lights_r)

    # ============================ EB_Plate（牌照面） ============================
    add("EB_Plate", [plate_face(0.0, 0.548, -0.821, 0.190, 0.110)])

    # ============================ 转向组：EB_Steer_Metal ============================
    sm = []
    # 前叉下筒 + 镀铬内管 + 防尘位置
    for sx in (-1.0, 1.0):
        sm.append(cylinder((sx * 0.089, 0.565, 0.548), (sx * 0.089, 0.244, 0.596), 0.021, seg=14, r1=0.018, uv_scale=8.0))
        sm.append(cylinder((sx * 0.089, 0.728, 0.527), (sx * 0.089, 0.566, 0.547), 0.0135, seg=12, uv_scale=8.0))
    # 上下联板（旋转使前倾角自然）
    sm.append(box(0.0, 0.730, 0.526, 0.222, 0.022, 0.056, taper=0.92, rot_x=-10.0, uv_scale=6.0))
    sm.append(box(0.0, 0.682, 0.534, 0.210, 0.020, 0.050, taper=0.95, rot_x=-10.0, uv_scale=6.0))
    # 转向立管 / 把立 / 车把
    sm.append(cylinder((0.0, 0.695, 0.533), (0.0, 0.790, 0.512), 0.016, seg=12, uv_scale=8.0))
    sm.append(cylinder((0.0, 0.760, 0.518), (0.0, 0.978, 0.474), 0.023, seg=14, r1=0.018, uv_scale=8.0))
    sm.append(box(0.0, 0.982, 0.471, 0.066, 0.030, 0.040, taper=0.9, rot_x=-8.0, uv_scale=6.0))
    sm.append(cylinder((-0.175, 0.986, 0.468), (0.175, 0.986, 0.468), 0.014, seg=12, uv_scale=8.0))
    for sx in (-1.0, 1.0):
        sm.append(cylinder((sx * 0.175, 0.986, 0.468), (sx * 0.300, 0.992, 0.436), 0.012, seg=10, uv_scale=8.0))
        sm.append(cylinder((sx * 0.300, 0.992, 0.436), (sx * 0.314, 0.993, 0.432), 0.016, seg=10, uv_scale=8.0))
        # 刹车牛角（曲线杆）+ 油杯 + 卡箍
        sm.append(tube_path([(sx * 0.196, 0.997, 0.482), (sx * 0.245, 0.993, 0.487),
                             (sx * 0.292, 0.984, 0.474)], 0.0052, seg=6, uv_scale=10.0))
        sm.append(cylinder((sx * 0.178, 0.988, 0.468), (sx * 0.208, 0.988, 0.468), 0.019, seg=10, uv_scale=8.0))
        sm.append(box(sx * 0.202, 1.006, 0.470, 0.036, 0.018, 0.030, taper=0.9, uv_scale=8.0))
        # 后视镜杆
        sm.append(tube_path([(sx * 0.182, 1.000, 0.462), (sx * 0.212, 1.060, 0.444),
                             (sx * 0.238, 1.135, 0.422)], 0.0048, seg=6, uv_scale=10.0))
        # 镜片（镀铬面，朝后 -Z）
        sm.append(ellipsoid(sx * 0.247, 1.176, 0.389, 0.048, 0.034, 0.004, seg=12, rings=6,
                            rot_x=-6.0, rot_z=sx * -8.0, uv_scale=6.0))
    # 前轴 + 六角螺母
    sm.append(cylinder((-0.080, AXLE_Y, FRONT_Z), (0.080, AXLE_Y, FRONT_Z), 0.013, seg=12, uv_scale=8.0))
    for sx in (-1.0, 1.0):
        sm.append(cylinder((sx * 0.078, AXLE_Y, FRONT_Z), (sx * 0.090, AXLE_Y, FRONT_Z), 0.021, seg=6, uv_scale=8.0))
    # 前挡泥板支杆（每侧前后各一根）
    for sx in (-1.0, 1.0):
        sm.append(tube_path([(sx * 0.074, AXLE_Y, FRONT_Z), (sx * 0.066, 0.448, 0.747)], 0.0034, seg=5, uv_scale=10.0))
        sm.append(tube_path([(sx * 0.074, AXLE_Y, FRONT_Z), (sx * 0.062, 0.147, 0.827)], 0.0034, seg=5, uv_scale=10.0))
    # 大灯圆角矩形镀铬圈（横向灯组，对齐真实新国标车的一体式横条灯）
    bez = []
    for bi in range(28):
        ba = TAU * bi / 28.0
        bqx, bqy = _super_xy(math.cos(ba), math.sin(ba), 0.090, 0.029, 3.4)
        bez.append((bqx, 0.825 + bqy, 0.5575))
    bez.append(bez[0])
    sm.append(tube_path(bez, 0.0038, seg=6, uv_scale=10.0, caps=False))
    # 刹车卡钳支架
    sm.append(box(0.056, 0.302, 0.600, 0.022, 0.056, 0.036, taper=0.9, rot_x=18.0, uv_scale=8.0))
    # 钥匙门圈
    sm.append(torus_axis((0.0, 0.993, 0.450), (0.0, 0.5, 0.86), 0.012, 0.0035, seg=14, tube_seg=5, uv_scale=10.0))
    add("EB_Steer_Metal", sm)

    # ============================ 转向组：EB_Steer_Dark ============================
    sd = []
    for sx in (-1.0, 1.0):
        # 握把 + 三道防滑环
        g0 = (sx * 0.196, 0.988, 0.464)
        g1 = (sx * 0.296, 0.992, 0.437)
        sd.append(cylinder(g0, g1, 0.021, seg=12, r1=0.023, uv_scale=9.0))
        gd = _norm(_sub(g1, g0))
        for t in (0.34, 0.52, 0.70):
            c = _add(g0, _mul(_sub(g1, g0), t))
            sd.append(torus_axis(c, gd, 0.0228, 0.0034, seg=10, tube_seg=4, uv_scale=10.0))
        # 前叉防尘套
        sd.append(cylinder((sx * 0.089, 0.555, 0.549), (sx * 0.089, 0.576, 0.546), 0.0235, seg=12, uv_scale=8.0))
        # 后视镜壳（镜片后面）
        sd.append(ellipsoid(sx * 0.247, 1.176, 0.407, 0.060, 0.045, 0.019, seg=16, rings=8,
                            rot_x=-6.0, rot_z=sx * -8.0, uv_scale=5.0))
        # 刹车线（从牛角到前叉下行）
        cable = [(sx * 0.198, 0.995, 0.480), (sx * 0.176, 0.910, 0.505),
                 (sx * 0.132, 0.810, 0.530), (sx * 0.098, 0.700, 0.545),
                 (sx * 0.096, 0.610, 0.552)]
        sd.append(tube_path(cable, 0.0042, seg=5, uv_scale=8.0))
    # 仪表壳（倾斜，面向骑手）
    sd.append(box(0.0, 1.033, 0.483, 0.170, 0.062, 0.072, taper=0.80, rot_x=-22.0, uv_scale=6.0))
    sd.append(ellipsoid(0.0, 1.010, 0.466, 0.088, 0.028, 0.050, seg=14, rings=6, uv_scale=6.0))
    # 大灯黑色灯座（横向圆角矩形，嵌在前围板上）
    sd.append(loft_z_super([
        (0.498, 0.825, 0.090, 0.031),
        (0.530, 0.825, 0.102, 0.039),
        (0.552, 0.825, 0.094, 0.033),
    ], seg=24, power=3.4, uv_scale=5.0))
    # 前转向灯壳 + 短杆（前围两侧竖条形）
    for sx in (-1.0, 1.0):
        sd.append(ellipsoid(sx * 0.150, 0.800, 0.500, 0.015, 0.010, 0.030, seg=12, rings=6, uv_scale=6.0))
        sd.append(cylinder((sx * 0.146, 0.800, 0.494), (sx * 0.152, 0.800, 0.499), 0.007, seg=8, uv_scale=8.0))
    # 前刹车卡钳
    sd.append(ellipsoid(0.060, 0.312, 0.600, 0.019, 0.046, 0.034, seg=14, rings=8, rot_x=18.0, uv_scale=6.0))
    # 车把线束包布
    sd.append(tube_path([(0.0, 0.985, 0.457), (0.020, 0.930, 0.478), (0.0, 0.860, 0.508),
                         (-0.020, 0.790, 0.528)], 0.0085, seg=7, uv_scale=8.0))
    add("EB_Steer_Dark", sd)

    # ============================ 转向组：EB_Steer_Body ============================
    sb = []
    # 前挡泥板弧形薄壳（θ 26°→154°，紧贴轮胎，不向前悬挑）
    sb.append(sweep_x(rounded_rect_profile(0.118, 0.010, 0.003), (0.0, AXLE_Y, FRONT_Z), 0.253,
                      math.radians(20), math.radians(160), seg=30, closed_arc=False, uv_scale=5.0))
    add("EB_Steer_Body", sb)

    # ============================ 转向组：EB_Steer_Light ============================
    sl = []
    # 横向主透镜（圆角矩形灯组，嵌在前围上）+ 上沿贯穿式 DRL 灯眉 + 左右双投影
    sl.append(loft_z_super([
        (0.548, 0.822, 0.082, 0.023),
        (0.560, 0.822, 0.076, 0.019),
    ], seg=26, power=3.4, uv_scale=4.0))
    sl.append(box(0.0, 0.850, 0.556, 0.130, 0.006, 0.008, taper=0.96, uv_scale=4.0))
    for sx in (-1.0, 1.0):
        sl.append(ellipsoid(sx * 0.040, 0.816, 0.558, 0.017, 0.013, 0.006, seg=14, rings=7, uv_scale=4.0))
    # 仪表屏（朝骑手，略后倾）
    sl.append(box(0.0, 1.0245, 0.4470, 0.110, 0.040, 0.008, taper=0.92, rot_x=-22.0, uv_scale=4.0))
    # 前转向灯透镜
    for sx in (-1.0, 1.0):
        sl.append(ellipsoid(sx * 0.158, 0.800, 0.503, 0.010, 0.008, 0.024, seg=12, rings=6, uv_scale=4.0))
    add("EB_Steer_Light", sl)

    # ============================ 车轮：轮胎 + 轮辋 ============================
    def build_wheel(tag, z, rear=False):
        tire_prims = []
        # 主胎体：椭圆截面绕 X 轴旋转
        tire_prims.append(sweep_x(ellipse_profile(0.068, 0.068, 12), (0.0, AXLE_Y, z), 0.204,
                                  0.0, TAU, seg=34, closed_arc=True, uv_scale=2.6, cap_ends=False))
        # 交错斜向胎块（左右两排，共 28 块）
        for k in range(14):
            a = TAU * (k + 0.5) / 14.0
            radial = (0.0, math.cos(a), math.sin(a))
            tangent = (0.0, -math.sin(a), math.cos(a))
            for side in (-1.0, 1.0):
                ang = math.radians(side * 26.0)
                u_dir = _norm(_add(_mul(tangent, math.cos(ang)), _mul((side, 0.0, 0.0), math.sin(ang))))
                w_dir = radial
                v_dir = _norm(_cross(w_dir, u_dir))
                center = _add((0.0, AXLE_Y, z), _add(_mul(radial, 0.2372), _mul((side, 0.0, 0.0), 0.0135)))
                tire_prims.append(obb(center, u_dir, v_dir, w_dir, 0.021, 0.0075, 0.0055, uv_scale=8.0))
        # 胎侧装饰环（左右各一）
        for sx in (-1.0, 1.0):
            tire_prims.append(torus_axis((sx * 0.0295, AXLE_Y, z), (1.0, 0.0, 0.0), 0.211, 0.0034,
                                         seg=26, tube_seg=4, uv_scale=6.0))
        add("EB_Tire_" + tag, tire_prims)

        rim_prims = []
        # 轮辋滚筒（椭圆/圆角矩形截面绕 X 轴）
        rim_prims.append(sweep_x(rounded_rect_profile(0.040, 0.038, 0.006), (0.0, AXLE_Y, z), 0.151,
                                 0.0, TAU, seg=34, closed_arc=True, uv_scale=5.0, cap_ends=False))
        # 轮毂/轮毂电机盖
        if not rear:
            rim_prims.append(cylinder((-0.046, AXLE_Y, z), (0.046, AXLE_Y, z), 0.044, seg=18, uv_scale=7.0))
            hub_r = 0.040
        else:
            # 后轮毂电机：主鼓 + 两侧端盖 + 周向散热鳍
            rim_prims.append(cylinder((-0.050, AXLE_Y, z), (0.050, AXLE_Y, z), 0.070, seg=22, uv_scale=7.0))
            for sx in (-1.0, 1.0):
                rim_prims.append(cylinder((sx * 0.050, AXLE_Y, z), (sx * 0.058, AXLE_Y, z), 0.062, seg=20, uv_scale=7.0))
            for k in range(10):
                a = TAU * k / 10.0
                radial = (0.0, math.cos(a), math.sin(a))
                tangent = (0.0, -math.sin(a), math.cos(a))
                center = _add((0.0, AXLE_Y, z), _mul(radial, 0.078))
                rim_prims.append(obb(center, radial, tangent, (1.0, 0.0, 0.0), 0.016, 0.0045, 0.062, uv_scale=7.0))
            hub_r = 0.066
        # 5 分叉铸造辐条
        for k in range(5):
            a = TAU * k / 5.0 + 0.18
            def rp(ang, rad):
                return (0.0, AXLE_Y + math.cos(ang) * rad, z + math.sin(ang) * rad)
            p_hub = rp(a, hub_r * 0.86)
            p_split = rp(a, 0.094)
            p_rim_l = rp(a + math.radians(11.0), 0.138)
            p_rim_r = rp(a - math.radians(11.0), 0.138)
            rim_prims.append(cylinder(p_hub, p_split, 0.0125, seg=8, r1=0.0105, caps=False, uv_scale=8.0))
            rim_prims.append(cylinder(p_split, p_rim_l, 0.0098, seg=8, r1=0.0072, caps=False, uv_scale=8.0))
            rim_prims.append(cylinder(p_split, p_rim_r, 0.0098, seg=8, r1=0.0072, caps=False, uv_scale=8.0))
            rim_prims.append(ellipsoid(p_split[0], p_split[1], p_split[2], 0.0135, 0.0135, 0.0135,
                                       seg=8, rings=4, uv_scale=8.0))
        # 前轮：花瓣形带槽刹车盘（右侧 +X）
        if not rear:
            rim_prims.append(disc_x(0.048, 0.052, AXLE_Y, z, 0.052,
                                    lambda a: 0.094 + 0.0026 * math.sin(a * 6.0), seg=40, uv_scale=8.0))
            # 刹车盘内星爪（5 个短臂）
            for k in range(5):
                a = TAU * k / 5.0 + 0.3
                p0 = (0.045, AXLE_Y + math.cos(a) * 0.036, z + math.sin(a) * 0.036)
                p1 = (0.045, AXLE_Y + math.cos(a) * 0.066, z + math.sin(a) * 0.066)
                rim_prims.append(cylinder(p0, p1, 0.008, seg=6, caps=False, uv_scale=8.0))
            # 6 颗浮动盘铆钉（小凸点）
            for k in range(6):
                a = TAU * k / 6.0
                rim_prims.append(cylinder((0.052, AXLE_Y + math.cos(a) * 0.064, z + math.sin(a) * 0.064),
                                          (0.055, AXLE_Y + math.cos(a) * 0.064, z + math.sin(a) * 0.064),
                                          0.0042, seg=6, uv_scale=8.0))
        # 轮轴 + 六角螺母
        rim_prims.append(cylinder((-0.082, AXLE_Y, z), (0.082, AXLE_Y, z), 0.012, seg=10, uv_scale=8.0))
        for sx in (-1.0, 1.0):
            rim_prims.append(cylinder((sx * 0.078, AXLE_Y, z), (sx * 0.090, AXLE_Y, z), 0.020, seg=6, uv_scale=8.0))
        add("EB_Rim_" + tag, rim_prims)

    build_wheel("F", FRONT_Z, rear=False)
    build_wheel("R", REAR_Z, rear=True)
    return parts


# ---------------------------------------------------------------------------
# PBR 贴图（numpy + PIL，全部程序化生成）
# ---------------------------------------------------------------------------
def generate_textures():
    import numpy as np
    from PIL import Image, ImageDraw, ImageFont, ImageFilter

    os.makedirs(TEX_DIR, exist_ok=True)
    logs = {}
    rng = np.random.default_rng(20261219)

    def fft_noise(size, seed, kx_sigma, ky_sigma, highpass=False):
        r = np.random.default_rng(seed)
        white = r.standard_normal((size, size)).astype(np.float32)
        F = np.fft.fft2(white)
        fy = np.fft.fftfreq(size)[:, None] * size
        fx = np.fft.fftfreq(size)[None, :] * size
        filt = np.exp(-(fx / kx_sigma) ** 2 - (fy / ky_sigma) ** 2)
        if highpass:
            filt = 1.0 - filt
        out = np.real(np.fft.ifft2(F * filt)).astype(np.float32)
        out -= out.mean()
        s = out.std()
        return out / s if s > 1e-6 else out

    def to_normal(height, strength):
        dx = (np.roll(height, -1, axis=1) - np.roll(height, 1, axis=1)) * 0.5
        dy = (np.roll(height, -1, axis=0) - np.roll(height, 1, axis=0)) * 0.5
        nx, ny, nz = -dx * strength, -dy * strength, np.ones_like(height)
        ln = np.sqrt(nx * nx + ny * ny + nz * nz)
        nx, ny, nz = nx / ln, ny / ln, nz / ln
        rgb = np.stack([(nx * 0.5 + 0.5), (ny * 0.5 + 0.5), (nz * 0.5 + 0.5)], axis=-1)
        return np.clip(rgb * 255.0 + 0.5, 0, 255).astype(np.uint8)

    def save_rgb(name, arr):
        path = os.path.join(TEX_DIR, name)
        Image.fromarray(arr, "RGB").save(path, optimize=True)
        logs[name] = {"bytes": os.path.getsize(path), "kind": "RGB"}
        print("texture", name, logs[name]["bytes"])

    def save_rgba(name, rgba):
        path = os.path.join(TEX_DIR, name)
        Image.fromarray(rgba, "RGBA").save(path, optimize=True)
        logs[name] = {"bytes": os.path.getsize(path), "kind": "RGBA"}
        print("texture", name, logs[name]["bytes"])

    N = 1024
    # 1) 车漆：橘皮 + 细密金属闪片（很轻，避免车身变成砂纸）
    peel = fft_noise(N, 101, 11, 11)
    fine = fft_noise(N, 102, 90, 90)
    flake_src = np.random.default_rng(103).standard_normal((N, N)).astype(np.float32)
    flake_mask = (flake_src > 2.35).astype(np.float32)
    flake_h = fft_noise(N, 104, 5, 5) * flake_mask
    h_paint = peel * 0.55 + fine * 0.25 + flake_h * 1.1
    save_rgb("HeroPaint_Normal.png", to_normal(h_paint, 0.42))

    # 2) 拉丝金属：沿长度方向（v）拉丝，横向（u）细密变化
    streak = fft_noise(N, 201, 85, 5)
    fine_m = fft_noise(N, 202, 130, 130)
    brushed = fft_noise(N, 203, 30, 2.5)
    h_metal = streak * 0.7 + brushed * 0.28 + fine_m * 0.12
    save_rgb("HeroMetal_Normal.png", to_normal(h_metal, 0.85))
    smooth = np.clip(0.86 + 0.09 * streak + 0.03 * brushed, 0.62, 1.0)
    mask = np.zeros((N, N, 4), np.uint8)
    mask[..., 0] = 255  # metallic = 1 (乘以材质 _Metallic)
    mask[..., 1] = 255
    mask[..., 2] = 255
    mask[..., 3] = np.clip(smooth * 255.0 + 0.5, 0, 255).astype(np.uint8)
    save_rgba("HeroMetal_Mask.png", mask)

    # 3) 橡胶：细颗粒 + 轻微裂纹
    grain = fft_noise(N, 301, 150, 150)
    mid = fft_noise(N, 302, 42, 42)
    cracks = np.abs(fft_noise(N, 303, 26, 26))
    cracks = np.clip(cracks - 1.1, 0, 3.0) * -1.0
    h_rubber = grain * 0.55 + mid * 0.35 + cracks * 0.9
    save_rgb("HeroRubber_Normal.png", to_normal(h_rubber, 0.95))

    # 4) 塑料/皮革：细皮纹颗粒
    d_mid = fft_noise(N, 401, 55, 55)
    d_fine = fft_noise(N, 402, 150, 150)
    d_cell = np.abs(fft_noise(N, 403, 36, 36))
    d_cell = np.clip(d_cell - 0.9, -3.0, 0.6)
    h_dark = d_mid * 0.50 + d_fine * 0.25 + d_cell * 0.55
    save_rgb("HeroDark_Normal.png", to_normal(h_dark, 0.80))
    dm = np.zeros((N, N, 4), np.uint8)
    ds = np.clip(0.86 + 0.08 * d_mid + 0.03 * d_fine, 0.64, 1.0)
    dm[..., 3] = np.clip(ds * 255.0 + 0.5, 0, 255).astype(np.uint8)
    save_rgba("HeroDark_Mask.png", dm)

    # 5) 牌照（白底蓝字，深圳风格，写明游戏虚构）
    PW, PH = 1024, 576
    bg = np.zeros((PH, PW, 3), np.float32)
    bg[..., 0] = 238; bg[..., 1] = 241; bg[..., 2] = 245
    dirt = np.random.default_rng(501).standard_normal((PH, PW)).astype(np.float32)
    dirt = np.fft.ifft2(np.fft.fft2(dirt) * np.exp(-((np.fft.fftfreq(PW)[None, :] * 30) ** 2 +
                                                     (np.fft.fftfreq(PH)[:, None] * 30) ** 2))).real
    dirt = (dirt - dirt.mean()) / (dirt.std() + 1e-6)
    yy = np.linspace(0, 1, PH)[:, None]
    grime = np.clip((yy - 0.55) * 1.2, 0, 1) * np.clip((dirt + 1.0) * 0.35, 0, 1)
    bg *= (1.0 - 0.16 * grime[..., None])
    bg += (np.clip(dirt, -2, 2) * 2.0)[..., None]
    plate = Image.fromarray(np.clip(bg, 0, 255).astype(np.uint8), "RGB")
    draw = ImageDraw.Draw(plate)
    BLUE = (18, 66, 142)
    BLUE_D = (12, 45, 105)

    def load_font(names, size):
        for p in names:
            try:
                if os.path.isfile(p):
                    return ImageFont.truetype(p, size)
            except Exception:
                pass
        return ImageFont.load_default()

    font_dir = os.path.join(os.environ.get("WINDIR", r"C:\Windows"), "Fonts")
    f_big = load_font([os.path.join(font_dir, "msyhbd.ttc"), os.path.join(font_dir, "simhei.ttf")], 150)
    f_mid = load_font([os.path.join(font_dir, "msyhbd.ttc"), os.path.join(font_dir, "simhei.ttf")], 74)
    f_small = load_font([os.path.join(font_dir, "msyh.ttc"), os.path.join(font_dir, "simhei.ttf")], 34)
    f_tiny = load_font([os.path.join(font_dir, "msyh.ttc"), os.path.join(font_dir, "simhei.ttf")], 26)
    # 外框 + 内框（圆角）
    draw.rounded_rectangle([16, 16, PW - 16, PH - 16], radius=42, outline=BLUE, width=22)
    draw.rounded_rectangle([54, 54, PW - 54, PH - 54], radius=26, outline=BLUE, width=5)
    # 版式：上行 深圳 + 电动自行车；中行大号编号；右下角注明游戏虚构
    draw.text((78, 74), "深圳", font=f_big, fill=BLUE_D)
    draw.text((520, 126), "电动自行车", font=f_mid, fill=BLUE)
    draw.line([(80, 252), (PW - 80, 252)], fill=BLUE, width=6)
    # 编号居中
    num = "D·C2026"
    bbox = draw.textbbox((0, 0), num, font=f_big)
    tw = bbox[2] - bbox[0]
    draw.text(((PW - tw) // 2 - 6, 286), num, font=f_big, fill=BLUE_D)
    draw.text((PW - 322, 470), "游戏虚构号牌", font=f_tiny, fill=(70, 86, 110))

    # 轻微做旧：边缘高光/划痕
    overlay = Image.new("RGBA", (PW, PH), (0, 0, 0, 0))
    od = ImageDraw.Draw(overlay)
    grng = np.random.default_rng(502)
    for _ in range(26):
        x0 = int(grng.integers(20, PW - 20)); y0 = int(grng.integers(20, PH - 20))
        x1 = x0 + int(grng.integers(-70, 70)); y1 = y0 + int(grng.integers(-8, 8))
        od.line([(x0, y0), (x1, y1)], fill=(120, 130, 145, int(grng.integers(10, 34))), width=1)
    plate = Image.alpha_composite(plate.convert("RGBA"), overlay).convert("RGB")
    plate = plate.filter(ImageFilter.UnsharpMask(radius=1.2, percent=60, threshold=2))
    plate_path = os.path.join(TEX_DIR, "HeroPlate_BaseColor.png")
    plate.save(plate_path, optimize=True)
    logs["HeroPlate_BaseColor.png"] = {"bytes": os.path.getsize(plate_path), "kind": "RGB", "size": [PW, PH]}
    print("texture HeroPlate_BaseColor.png", logs["HeroPlate_BaseColor.png"]["bytes"])
    return logs


# ---------------------------------------------------------------------------
# OBJ 写出与清单
# ---------------------------------------------------------------------------
def write_obj(path, part_name, part):
    grid = 4
    cell_w = 1.0 / grid
    verts, norms, uvs, faces = [], [], [], []
    for pr in part:
        verts.extend(pr.verts)
        norms.extend(pr.norms)
        # 贴图 UV 已按米缩放，这里保持原样（不再塞进 4x4 网格，避免平铺纹理被压缩）
        uvs.extend(pr.uvs)
        base = len(verts) - len(pr.verts)
        for f in pr.faces:
            faces.append(tuple(i + base for i in f))
    # 绕序自检：几何法线必须与顶点法线同向
    clean_faces = []
    flipped = 0
    for f in faces:
        if len(set(f)) < 3:
            continue
        p0, p1, p2 = verts[f[0]], verts[f[1]], verts[f[2]]
        e1 = _sub(p1, p0); e2 = _sub(p2, p0)
        g = _cross(e1, e2)
        if _dot(g, g) < 1e-16:
            continue
        av = (0.0, 0.0, 0.0)
        for idx in f:
            av = _add(av, norms[idx])
        if _dot(g, av) < 0.0:
            f = tuple(reversed(f))
            flipped += 1
        clean_faces.append(f)
    with open(path, "w", encoding="utf-8", newline="\n") as fh:
        fh.write("# 深圳电鸡模拟器 · 主角电鸡高精度 V2 · 程序化生成（自制，CC0 级别自有许可）\n")
        fh.write("# 生成器: game/Tools/Ebike/generate_ebike_detail_v2.py\n")
        fh.write("# 单位: 米；原点在底部中心；+Z 为车头；+X 为右\n")
        fh.write("o %s\n" % part_name)
        for v in verts:
            fh.write("v %.5f %.5f %.5f\n" % v)
        for t in uvs:
            fh.write("vt %.5f %.5f\n" % t)
        for n in norms:
            fh.write("vn %.5f %.5f %.5f\n" % n)
        for fa in clean_faces:
            fh.write("f " + " ".join("%d/%d/%d" % (i + 1, i + 1, i + 1) for i in fa) + "\n")
    xs = [v[0] for v in verts]; ys = [v[1] for v in verts]; zs = [v[2] for v in verts]
    return {
        "material": PART_MATERIAL[part_name],
        "vertices": len(verts),
        "triangles": sum(len(f) - 2 for f in clean_faces),
        "flipped_faces_repaired": flipped,
        "bbox_min": [round(min(xs), 4), round(min(ys), 4), round(min(zs), 4)],
        "bbox_max": [round(max(xs), 4), round(max(ys), 4), round(max(zs), 4)],
    }


def main():
    os.makedirs(MODEL_DIR, exist_ok=True)
    os.makedirs(LOG_DIR, exist_ok=True)
    parts = build_parts()
    report = {
        "generator": "game/Tools/Ebike/generate_ebike_detail_v2.py",
        "generatedAt": "2026-12-19",
        "coordinateSystem": "米；原点底部中心；+Z 车头；+X 右；+Y 上",
        "materials": HERO_MATERIALS,
        "parts": {},
        "total_vertices": 0,
        "total_triangles": 0,
    }
    for name in sorted(parts.keys()):
        path = os.path.join(MODEL_DIR, name + ".obj")
        stats = write_obj(path, name, [parts[name]])
        report["parts"][name] = stats
        report["total_vertices"] += stats["vertices"]
        report["total_triangles"] += stats["triangles"]
    print("hero scooter parts=%d  vertices=%d  triangles=%d" % (
        len(report["parts"]), report["total_vertices"], report["total_triangles"]))

    # 更新 Assets manifest：保留骑手/外卖箱条目，替换电鸡条目
    manifest_path = os.path.join(MODEL_DIR, "manifest.json")
    manifest = {}
    if os.path.isfile(manifest_path):
        with open(manifest_path, encoding="utf-8") as f:
            manifest = json.load(f)
    old_parts = manifest.get("parts", {})
    for k in list(old_parts.keys()):
        if k.startswith("EB_"):
            old_parts.pop(k, None)
    old_parts.update(report["parts"])
    manifest.update({
        "asset": "EB_电鸡精细",
        "kind": "vehicle_scooter_with_rider",
        "source": "电鸡本体=自制程序化几何 V3（generate_ebike_detail_v2.py，2026-12-19 参照真实新国标电鸡重做方正板件）；骑手/外卖箱沿用 generate_art_assets.py 与 SF3D 资产",
        "license": "本仓库自有授权，可商用；无外部模型、无 AI 生成素材；外卖箱按 Stability AI Community License",
        "generator": "game/Tools/Ebike/generate_ebike_detail_v2.py（电鸡 V3）+ game/Tools/Art/generate_art_assets.py（骑手）",
        "topologyVersion": "hero-v3-20261219",
        "units": "meter",
        "forward": "+Z（M0 前进方向）",
        "origin": "底部中心（y=0）",
        "materials": {**HERO_MATERIALS},
        "parts": old_parts,
        "heroV2": {
            "generatedAt": "2026-12-19",
            "parts": report["parts"],
            "total_vertices": report["total_vertices"],
            "total_triangles": report["total_triangles"],
        },
    })
    all_tris = sum(int(v.get("triangles", 0)) for v in old_parts.values())
    all_faces = sum(int(v.get("faces", 0)) for v in old_parts.values())
    manifest["total_triangles"] = all_tris
    manifest["total_faces"] = all_faces
    with open(manifest_path, "w", encoding="utf-8", newline="\n") as f:
        json.dump(manifest, f, ensure_ascii=False, indent=2)
        f.write("\n")

    # 骑手/外卖箱部件沿用旧文件，不在本轮生成；manifest 三角数用于预算参考
    rider_tris = sum(int(v.get("triangles", 0)) for k, v in old_parts.items() if not k.startswith("EB_"))
    report["afterMerge"] = {
        "heroScooterTriangles": report["total_triangles"],
        "riderAndLegacyTriangles": rider_tris,
        "estimatedPrefabTriangles": report["total_triangles"] + rider_tris,
    }

    # 贴图
    if "--no-textures" not in sys.argv:
        tex_logs = generate_textures()
        report["textures"] = tex_logs
    else:
        report["textures"] = {}

    # 写生成报告 + 工程侧副本
    with open(os.path.join(LOG_DIR, "ebike-hero-v2-generate.json"), "w", encoding="utf-8", newline="\n") as f:
        json.dump(report, f, ensure_ascii=False, indent=2)
        f.write("\n")
    with open(os.path.join(TOOL_DIR, "manifest_hero_v2.json"), "w", encoding="utf-8", newline="\n") as f:
        json.dump(report, f, ensure_ascii=False, indent=2)
        f.write("\n")
    print("estimated prefab tris (scooter + rider/box objs):", report["afterMerge"]["estimatedPrefabTriangles"])
    print("wrote", manifest_path)


if __name__ == "__main__":
    main()