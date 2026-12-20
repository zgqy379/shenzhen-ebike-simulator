#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
深圳电鸡模拟器 · 主角电鸡 V2 离线照棚渲染（numpy z-buffer，不依赖 Blender / GPU）。

用途：在进团结引擎之前，对 generate_ebike_detail_v2.py 生成的 OBJ 做几何与比例的
可执行验证（轮廓、轮胎/轮辋/刹车盘、前叉/车把/后视镜、后货架/减震、尾灯、牌照文字）。
渲染是近似 PBR（GGX 高光 + 半球环境 + 接地投影 + 牌照贴图采样），不代表引擎最终光照。

用法：
    python game/Tools/Ebike/render_hero_preview.py --out <目录>
"""
import argparse
import json
import math
import os
import sys

import numpy as np
from PIL import Image, ImageFilter

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__)))))
MODEL_DIR = os.path.join(ROOT, "game", "Assets", "Models", "EbikeDetail")
TEX_DIR = os.path.join(ROOT, "game", "Assets", "Textures", "EbikeDetail")

# 与 generate_ebike_detail_v2.HERO_MATERIALS 保持一致（渲染近似用线性反照率）
MATERIALS = {
    "Body":       {"albedo": (0.255, 0.275, 0.300), "metallic": 0.35, "rough": 0.36, "emission": (0, 0, 0), "emis": 0.0},
    "Dark":       {"albedo": (0.036, 0.037, 0.040), "metallic": 0.00, "rough": 0.58, "emission": (0, 0, 0), "emis": 0.0},
    "Metal":      {"albedo": (0.720, 0.735, 0.770), "metallic": 1.00, "rough": 0.24, "emission": (0, 0, 0), "emis": 0.0},
    "Tire":       {"albedo": (0.024, 0.024, 0.026), "metallic": 0.00, "rough": 0.82, "emission": (0, 0, 0), "emis": 0.0},
    "LightFront": {"albedo": (0.50, 0.48, 0.40), "metallic": 0.00, "rough": 0.18, "emission": (1.0, 0.90, 0.68), "emis": 2.6},
    "LightRear":  {"albedo": (0.30, 0.02, 0.02), "metallic": 0.00, "rough": 0.30, "emission": (1.0, 0.10, 0.05), "emis": 3.2},
    "Plate":      {"albedo": (0.80, 0.82, 0.84), "metallic": 0.00, "rough": 0.70, "emission": (0, 0, 0), "emis": 0.0, "baseMap": "HeroPlate_BaseColor.png"},
}

# obj 部件 → 材质
PART_MAT = {
    "EB_Body": "Body", "EB_Seat": "Dark", "EB_Dark": "Dark", "EB_Metal": "Metal",
    "EB_LightRear": "LightRear", "EB_Plate": "Plate", "EB_Steer_Metal": "Metal",
    "EB_Steer_Dark": "Dark", "EB_Steer_Body": "Body", "EB_Steer_Light": "LightFront",
    "EB_Tire_F": "Tire", "EB_Tire_R": "Tire", "EB_Rim_F": "Metal", "EB_Rim_R": "Metal",
}

MAT_ORDER = list(MATERIALS.keys())
MAT_INDEX = {m: i for i, m in enumerate(MAT_ORDER)}


def load_obj(path):
    verts, norms, uvs, faces = [], [], [], []
    with open(path, encoding="utf-8") as fh:
        for line in fh:
            if line.startswith("v "):
                _, x, y, z = line.split()[:4]
                verts.append((float(x), float(y), float(z)))
            elif line.startswith("vt "):
                parts = line.split()
                uvs.append((float(parts[1]), float(parts[2]) if len(parts) > 2 else 0.0))
            elif line.startswith("vn "):
                parts = line.split()
                norms.append((float(parts[1]), float(parts[2]), float(parts[3])))
            elif line.startswith("f "):
                idx = []
                for tok in line.split()[1:]:
                    p = tok.split("/")
                    vi = int(p[0]) - 1
                    ti = int(p[1]) - 1 if len(p) > 1 and p[1] else -1
                    ni = int(p[2]) - 1 if len(p) > 2 and p[2] else -1
                    idx.append((vi, ti, ni))
                for k in range(1, len(idx) - 1):
                    faces.append((idx[0], idx[k], idx[k + 1]))
    v = np.array(verts, np.float32)
    vn = np.array(norms, np.float32) if norms else np.zeros_like(v)
    vt = np.array(uvs, np.float32) if uvs else np.zeros((len(v), 2), np.float32)
    f = np.array([[x[0] for x in tri] for tri in faces], np.int32)
    ft = np.array([[x[1] for x in tri] for tri in faces], np.int32)
    fn = np.array([[x[2] for x in tri] for tri in faces], np.int32)
    return v, vn, vt, f, ft, fn


def load_scene():
    parts = sorted(PART_MAT.keys())
    V, N, T, F, FT, FN, MID = [], [], [], [], [], [], []
    base_v = base_n = base_t = 0
    for pid, name in enumerate(parts):
        path = os.path.join(MODEL_DIR, name + ".obj")
        if not os.path.isfile(path):
            print("missing", path)
            continue
        v, vn, vt, f, ft, fn = load_obj(path)
        V.append(v); N.append(vn); T.append(vt)
        F.append(f + base_v); FT.append(ft + base_t); FN.append(fn + base_n)
        MID.append(np.full(len(f), MAT_INDEX[PART_MAT[name]], np.int16))
        base_v += len(v); base_n += len(vn); base_t += len(vt)
    return (np.concatenate(V), np.concatenate(N), np.concatenate(T),
            np.concatenate(F), np.concatenate(FT), np.concatenate(FN), np.concatenate(MID))


def make_camera(eye, target, fov_deg, W, H, up=(0, 1, 0)):
    eye = np.array(eye, np.float32); target = np.array(target, np.float32); up = np.array(up, np.float32)
    fwd = target - eye; fwd /= np.linalg.norm(fwd)
    right = np.cross(fwd, up); right /= np.linalg.norm(right)
    up2 = np.cross(right, fwd)
    f = (H * 0.5) / math.tan(math.radians(fov_deg) * 0.5)
    return {"eye": eye, "fwd": fwd, "right": right, "up": up2, "f": f, "W": W, "H": H}


def rasterize(scene, cam, colors_fn):
    V, VN, VT, F, FT, FN, MID = scene
    W, H = cam["W"], cam["H"]
    rel = V - cam["eye"]
    xv = rel @ cam["right"]; yv = rel @ cam["up"]; zv = rel @ cam["fwd"]
    zv_safe = np.maximum(zv, 1e-4)
    sx = W * 0.5 + cam["f"] * xv / zv_safe
    sy = H * 0.5 - cam["f"] * yv / zv_safe
    invz = 1.0 / zv_safe
    keep = (zv > 0.05)
    tri_keep = keep[F].all(axis=1)
    F2 = F[tri_keep]; FT2 = FT[tri_keep]; FN2 = FN[tri_keep]; MID2 = MID[tri_keep]
    # 顶点预乘 invz
    iz = invz[F2]
    zbuf = np.zeros((H, W), np.float32)
    mat_buf = np.full((H, W), -1, np.int16)
    pos_buf = np.zeros((H, W, 3), np.float32)
    nrm_buf = np.zeros((H, W, 3), np.float32)
    uv_buf = np.zeros((H, W, 2), np.float32)
    fx = sx[F2]; fy = sy[F2]
    minx = np.floor(fx.min(axis=1)).astype(np.int32)
    maxx = np.ceil(fx.max(axis=1)).astype(np.int32)
    miny = np.floor(fy.min(axis=1)).astype(np.int32)
    maxy = np.ceil(fy.max(axis=1)).astype(np.int32)
    x0 = fx[:, 0]; y0 = fy[:, 0]; x1 = fx[:, 1]; y1 = fy[:, 1]; x2 = fx[:, 2]; y2 = fy[:, 2]
    area = (x1 - x0) * (y2 - y0) - (x2 - x0) * (y1 - y0)
    # 保持两者顺序一致；面积接近 0 的退化三角形跳过
    good = np.abs(area) > 1e-7
    Wv = V[F2]; Nv = VN[FN2]; Tv = VT[FT2]
    inv_area = 1.0 / np.where(good, area, 1.0)
    count = 0
    for t in np.nonzero(good)[0]:
        xa, xb = max(0, minx[t]), min(W - 1, maxx[t])
        ya, yb = max(0, miny[t]), min(H - 1, maxy[t])
        if xa > xb or ya > yb:
            continue
        px = np.arange(xa, xb + 1, dtype=np.float32) + 0.5
        py = np.arange(ya, yb + 1, dtype=np.float32) + 0.5
        gx, gy = np.meshgrid(px, py)
        ia = inv_area[t]; a = area[t]
        w0 = ((x1[t] - gx) * (y2[t] - gy) - (x2[t] - gx) * (y1[t] - gy)) / a
        w1 = ((x2[t] - gx) * (y0[t] - gy) - (x0[t] - gx) * (y2[t] - gy)) / a
        w2 = 1.0 - w0 - w1
        inside = (w0 >= -1e-4) & (w1 >= -1e-4) & (w2 >= -1e-4)
        if not inside.any():
            continue
        izv = w0 * iz[t, 0] + w1 * iz[t, 1] + w2 * iz[t, 2]
        sub_z = zbuf[ya:yb + 1, xa:xb + 1]
        upd = inside & (izv > sub_z)
        if not upd.any():
            continue
        sub_z[upd] = izv[upd]
        mat_buf[ya:yb + 1, xa:xb + 1][upd] = MID2[t]
        # 透视校正重建世界坐标（用顶点世界坐标插值 + 屏幕空间重心 w 的 1/z 修正）
        p0, p1, p2 = Wv[t, 0], Wv[t, 1], Wv[t, 2]
        # 这里 w0,w1,w2 是以屏幕坐标表示的重心；乘以 invz 后归一化得到透视正确权重
        u0 = w0 * iz[t, 0]; u1 = w1 * iz[t, 1]; u2 = w2 * iz[t, 2]
        usum = np.maximum(u0 + u1 + u2, 1e-9)
        b0 = u0 / usum; b1 = u1 / usum; b2 = u2 / usum
        P = b0[..., None] * p0 + b1[..., None] * p1 + b2[..., None] * p2
        pos_buf[ya:yb + 1, xa:xb + 1][upd] = P[upd]
        n0, n1, n2 = Nv[t, 0], Nv[t, 1], Nv[t, 2]
        Nn = b0[..., None] * n0 + b1[..., None] * n1 + b2[..., None] * n2
        nrm_buf[ya:yb + 1, xa:xb + 1][upd] = Nn[upd]
        t0, t1, t2 = Tv[t, 0], Tv[t, 1], Tv[t, 2]
        UV = b0[..., None] * t0 + b1[..., None] * t1 + b2[..., None] * t2
        uv_buf[ya:yb + 1, xa:xb + 1][upd] = UV[upd]
        count += 1
    return zbuf, mat_buf, pos_buf, nrm_buf, uv_buf, count


def build_shadow_map(scene, light_dir, size=512, extent=2.6, res=2.6):
    V, VN, VT, F, FT, FN, MID = scene
    L = light_dir / np.linalg.norm(light_dir)
    gp = V - L[None, :] * (V[:, 1:2] / L[1])  # 沿光线压到地面 y=0
    gx = (gp[:, 0] / extent * 0.5 + 0.5) * size
    gz = (gp[:, 2] / extent * 0.5 + 0.5) * size
    buf = np.zeros((size, size), np.float32)
    for t in range(len(F)):
        a = F[t]
        xa, xb = max(0, int(math.floor(min(gx[a])))), min(size - 1, int(math.ceil(max(gx[a]))))
        za, zb = max(0, int(math.floor(min(gz[a])))), min(size - 1, int(math.ceil(max(gz[a]))))
        if xa > xb or za > zb:
            continue
        px = np.arange(xa, xb + 1, dtype=np.float32) + 0.5
        pz = np.arange(za, zb + 1, dtype=np.float32) + 0.5
        X, Z = np.meshgrid(px, pz)
        x0, x1, x2 = gx[a]; z0, z1, z2 = gz[a]
        den = (z1 - z2) * (x0 - x2) + (x2 - x1) * (z0 - z2)
        if abs(den) < 1e-6:
            continue
        w0 = ((z1 - z2) * (X - x2) + (x2 - x1) * (Z - z2)) / den
        w1 = ((z2 - z0) * (X - x2) + (x0 - x2) * (Z - z2)) / den
        w2 = 1.0 - w0 - w1
        inside = (w0 >= -0.02) & (w1 >= -0.02) & (w2 >= -0.02)
        buf[za:zb + 1, xa:xb + 1][inside] = 1.0
    img = Image.fromarray((buf * 255).astype(np.uint8), "L").filter(ImageFilter.GaussianBlur(9))
    soft = np.asarray(img, np.float32) / 255.0
    img2 = Image.fromarray((buf * 255).astype(np.uint8), "L").filter(ImageFilter.GaussianBlur(22))
    wide = np.asarray(img2, np.float32) / 255.0
    return np.clip(soft * 0.75 + wide * 0.45, 0, 1), extent


def env_color(d):
    """简易影棚环境：上方柔光箱 + 暖色地平线 + 冷色轮廓条。"""
    d = d / np.maximum(np.linalg.norm(d, axis=-1, keepdims=True), 1e-6)
    y = d[..., 1]
    up = np.clip(y, 0, 1)
    base = np.array([0.055, 0.065, 0.085], np.float32) + up[..., None] * np.array([0.26, 0.30, 0.36], np.float32)
    # 主光柔光箱（前上左）
    L1 = np.array([0.42, 0.76, 0.50], np.float32); L1 /= np.linalg.norm(L1)
    s1 = np.clip(d @ L1, 0, 1) ** 18
    base = base + s1[..., None] * np.array([1.25, 1.05, 0.78], np.float32)
    # 侧面冷色灯带
    L2 = np.array([-0.72, 0.35, -0.55], np.float32); L2 /= np.linalg.norm(L2)
    s2 = np.clip(d @ L2, 0, 1) ** 10
    base = base + s2[..., None] * np.array([0.45, 0.72, 1.05], np.float32)
    # 地面反射
    base = base + np.clip(-y, 0, 1)[..., None] * np.array([0.035, 0.035, 0.04], np.float32)
    return base


def shade(scene, cam, mat_buf, pos_buf, nrm_buf, uv_buf, shadow, shadow_extent, plate_tex, exposure=1.15):
    H, W = cam["H"], cam["W"]
    img = np.zeros((H, W, 3), np.float32)
    hit = mat_buf >= 0
    img[:] = np.array([0.035, 0.040, 0.052], np.float32)
    # 背景渐变
    yy = np.linspace(0, 1, H, dtype=np.float32)[:, None]
    img[:, :] = img[:, :] * (1.0 - 0.35 * yy[..., None])
    # 地面平面（命中失败处）：射线与 y=0 求交
    if True:
        px = (np.arange(W, dtype=np.float32) + 0.5 - W * 0.5) / cam["f"]
        py = -(np.arange(H, dtype=np.float32) + 0.5 - H * 0.5) / cam["f"]
        PX, PY = np.meshgrid(px, py)
        dz = 1.0
        rx = cam["fwd"][0] + cam["right"][0] * PX + cam["up"][0] * PY
        ry = cam["fwd"][1] + cam["right"][1] * PX + cam["up"][1] * PY
        rz = cam["fwd"][2] + cam["right"][2] * PX + cam["up"][2] * PY
        t_ground = np.where(ry < -1e-4, -cam["eye"][1] / ry, -1.0)
        gx = cam["eye"][0] + rx * t_ground
        gz = cam["eye"][2] + rz * t_ground
        ground_mask = (~hit) & (t_ground > 0) & (t_ground < 30)
        # 地面颜色：深色微反光摄影棚地胶，带径向渐暗
        dist = np.sqrt(gx * gx + gz * gz)
        floor = np.array([0.060, 0.064, 0.072], np.float32)[None, None, :] * np.exp(-dist * 0.22)[..., None]
        floor = floor + np.array([0.012, 0.014, 0.020], np.float32)
        # 影棚顶部柔光反射
        floor = floor + (np.exp(-((gx - 0.6) ** 2 + (gz - 0.4) ** 2) * 0.35) * 0.045)[..., None] * np.array([0.9, 1.0, 1.15], np.float32)
        # 阴影采样
        su = np.clip(((gx / shadow_extent) * 0.5 + 0.5) * shadow.shape[1], 0, shadow.shape[1] - 1).astype(np.int32)
        sv = np.clip(((gz / shadow_extent) * 0.5 + 0.5) * shadow.shape[0], 0, shadow.shape[0] - 1).astype(np.int32)
        sh = 1.0 - 0.82 * shadow[sv, su]
        floor = floor * sh[..., None]
        # 距离雾化融入背景
        fade = np.clip((dist - 1.8) / 4.0, 0, 1)[..., None]
        floor = floor * (1.0 - fade * 0.7) + img * fade * 0.7
        img[ground_mask] = floor[ground_mask]
    if not hit.any():
        return img

    P = pos_buf[hit]; N = nrm_buf[hit]; UV = uv_buf[hit]; MI = mat_buf[hit]
    N = N / np.maximum(np.linalg.norm(N, axis=1, keepdims=True), 1e-6)
    Vdir = cam["eye"][None, :] - P
    Vdir = Vdir / np.maximum(np.linalg.norm(Vdir, axis=1, keepdims=True), 1e-6)
    ndv_raw = (N * Vdir).sum(axis=1)
    flip = ndv_raw < 0
    N[flip] = -N[flip]
    ndv = np.clip(np.abs(ndv_raw), 1e-4, 1.0)

    albedo = np.zeros((len(P), 3), np.float32)
    metallic = np.zeros(len(P), np.float32)
    rough = np.zeros(len(P), np.float32)
    emis = np.zeros((len(P), 3), np.float32)
    for name, spec in MATERIALS.items():
        m = MI == MAT_INDEX[name]
        if not m.any():
            continue
        albedo[m] = spec["albedo"]
        metallic[m] = spec["metallic"]
        rough[m] = spec["rough"]
        emis[m] = np.array(spec["emission"], np.float32) * spec["emis"]
        if spec.get("baseMap") and plate_tex is not None:
            th, tw = plate_tex.shape[:2]
            u = np.mod(UV[m, 0], 1.0); v = np.mod(UV[m, 1], 1.0)
            # 图片第 0 行在上，v=1 在牌面上方
            ix = np.clip((u * (tw - 1)).astype(np.int32), 0, tw - 1)
            iy = np.clip(((1.0 - v) * (th - 1)).astype(np.int32), 0, th - 1)
            col = plate_tex[iy, ix].astype(np.float32) / 255.0
            albedo[m] = col ** 2.2  # 转到近似线性
    albedo = np.where(metallic[:, None] > 0.5, albedo * 0.92, albedo)

    # 光照：主光 / 补光 / 轮廓光
    Lkey = np.array([0.45, 0.80, 0.42], np.float32); Lkey /= np.linalg.norm(Lkey)
    Lfill = np.array([-0.55, 0.42, -0.72], np.float32); Lfill /= np.linalg.norm(Lfill)
    Lrim = np.array([0.10, 0.22, -0.97], np.float32); Lrim /= np.linalg.norm(Lrim)

    # 自阴影：沿主光方向在半影纹理中检查（用地面投影近似）
    # 对于表面本身，基于世界坐标估算主光遮挡
    Pg = P - Lkey[None, :] * (P[:, 1:2] / Lkey[1])
    su = np.clip(((Pg[:, 0] / shadow_extent) * 0.5 + 0.5) * shadow.shape[1], 0, shadow.shape[1] - 1).astype(np.int32)
    sv = np.clip(((Pg[:, 2] / shadow_extent) * 0.5 + 0.5) * shadow.shape[0], 0, shadow.shape[0] - 1).astype(np.int32)
    # 仅对不太高的点做遮挡衰减（阈值放宽，主要压暗底部）
    world_shadow = 1.0 - 0.55 * shadow[sv, su] * np.clip((P[:, 1] + 0.15) / 0.6, 0.0, 0.6)

    def ggx(N, V, L, rough, albedo, F0):
        Hh = L + V
        Hh = Hh / np.maximum(np.linalg.norm(Hh, axis=1, keepdims=True), 1e-6)
        ndl = np.clip((N * L).sum(axis=1), 0, 1)
        ndh = np.clip((N * Hh).sum(axis=1), 0, 1)
        vdh = np.clip((V * Hh).sum(axis=1), 0, 1)
        a = rough * rough
        a2 = a * a
        den = (ndh * ndh * (a2 - 1.0) + 1.0)
        D = a2 / (math.pi * den * den + 1e-6)
        k = (rough + 1.0) ** 2 / 8.0
        G = (ndl / (ndl * (1 - k) + k + 1e-6)) * (np.clip((N * V).sum(axis=1), 0, 1) / (np.clip((N * V).sum(axis=1), 0, 1) * (1 - k) + k + 1e-6))
        F = F0 + (1.0 - F0) * ((1.0 - vdh) ** 5)[:, None]
        spec = (D * G / (4.0 * ndl * np.clip((N * V).sum(axis=1), 0, 1) + 1e-4))[:, None] * F * ndl[:, None]
        diff = albedo * (1.0 - metallic[:, None]) * ndl[:, None] * (1.0 / math.pi)
        return spec, diff

    F0 = 0.04 * (1.0 - metallic[:, None]) + albedo * metallic[:, None]
    color = np.zeros((len(P), 3), np.float32)

    # 主光（暖白）
    ck = np.array([1.55, 1.42, 1.22], np.float32)
    spec, diff = ggx(N, Vdir, Lkey, rough, albedo, F0)
    color += (spec * 2.6 + diff * 3.4) * ck * world_shadow[:, None]
    # 补光（冷）
    cf = np.array([0.55, 0.68, 0.90], np.float32)
    spec, diff = ggx(N, Vdir, Lfill, rough, albedo, F0)
    color += (spec * 1.2 + diff * 1.6) * cf
    # 轮廓光
    cr = np.array([0.85, 0.92, 1.10], np.float32)
    spec, diff = ggx(N, Vdir, Lrim, rough, albedo, F0)
    color += (spec * 1.8 + diff * 0.9) * cr

    # 半球环境漫反射
    hemi = 0.5 + 0.5 * N[:, 1]
    amb = (0.10 + 0.28 * hemi)[:, None] * np.array([0.72, 0.84, 1.0], np.float32) * 0.6
    color += albedo * (1.0 - metallic[:, None]) * amb
    # 环境镜面反射
    Rdir = 2.0 * (N * Vdir).sum(axis=1, keepdims=True) * N - Vdir
    env = env_color(Rdir)
    fres = F0 + (1.0 - F0) * ((1.0 - ndv) ** 5)[:, None]
    gloss = np.clip(1.0 - rough, 0.0, 1.0) ** 2
    color += env * fres * (0.35 + 0.65 * metallic[:, None]) * (0.55 + 0.45 * gloss[:, None]) * 1.25

    # 自发光
    color += emis * 0.55
    # 轻微边缘光（菲涅尔）
    color += np.array([0.10, 0.12, 0.16], np.float32) * ((1.0 - ndv) ** 3)[:, None] * 0.5

    # 色调映射（ACES 近似）与 gamma
    x = color * exposure
    x = (x * (2.51 * x + 0.03)) / (x * (2.43 * x + 0.59) + 0.14)
    x = np.clip(x, 0, 1) ** (1.0 / 2.2)
    img[hit] = x
    # 暗角
    vy = np.linspace(-1, 1, H, dtype=np.float32)[:, None]
    vx = np.linspace(-1, 1, W, dtype=np.float32)[None, :]
    vig = np.clip(1.0 - 0.22 * (vx * vx + vy * vy), 0.0, 1.0)
    img *= vig[..., None]
    return img


def render_view(scene, shadow, shadow_extent, plate_tex, name, eye, target, fov, W, H, out_dir):
    cam = make_camera(eye, target, fov, W, H)
    zbuf, mat_buf, pos_buf, nrm_buf, uv_buf, count = rasterize(scene, cam, None)
    img = shade(scene, cam, mat_buf, pos_buf, nrm_buf, uv_buf, shadow, shadow_extent, plate_tex)
    arr = (np.clip(img, 0, 1) * 255.0 + 0.5).astype(np.uint8)
    path = os.path.join(out_dir, name)
    Image.fromarray(arr, "RGB").save(path, optimize=True)
    print("rendered", name, "tris_drawn=%d" % count, "bytes=%d" % os.path.getsize(path))
    return path


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--out", default=os.path.join(os.path.dirname(os.path.abspath(__file__)), "_preview_v2"))
    ap.add_argument("--width", type=int, default=1500)
    ap.add_argument("--height", type=int, default=1000)
    args = ap.parse_args()
    os.makedirs(args.out, exist_ok=True)
    scene = load_scene()
    V = scene[0]
    print("scene verts=%d tris=%d bbox min=%s max=%s" % (len(V), len(scene[3]), V.min(axis=0).round(3).tolist(), V.max(axis=0).round(3).tolist()))
    Lkey = np.array([0.45, 0.80, 0.42], np.float32)
    shadow, ext = build_shadow_map(scene, Lkey)
    plate_tex = None
    pp = os.path.join(TEX_DIR, "HeroPlate_BaseColor.png")
    if os.path.isfile(pp):
        plate_tex = np.asarray(Image.open(pp).convert("RGB"))
    W, H = args.width, args.height
    views = [
        ("01-前四分之三.png", (1.55, 1.12, 2.75), (0.0, 0.62, 0.02), 28),
        ("02-后四分之三.png", (-1.55, 1.16, -2.70), (0.0, 0.62, -0.02), 28),
        ("03-正侧视.png", (3.35, 0.86, 0.0), (0.0, 0.60, 0.0), 25),
        ("04-大灯仪表近景.png", (0.62, 1.22, 1.42), (0.0, 0.94, 0.50), 27),
        ("05-牌照尾灯近景.png", (-0.52, 0.80, -1.52), (0.0, 0.60, -0.74), 30),
        ("06-前轮前叉近景.png", (0.95, 0.30, 1.18), (0.0, 0.26, 0.60), 28),
    ]
    report = {"views": []}
    for name, eye, target, fov in views:
        p = render_view(scene, shadow, ext, plate_tex, name, eye, target, fov, W, H, args.out)
        report["views"].append({"file": name, "eye": list(eye), "target": list(target), "fov": fov, "path": p})
    with open(os.path.join(args.out, "preview-raster.json"), "w", encoding="utf-8", newline="\n") as f:
        json.dump(report, f, ensure_ascii=False, indent=2)
        f.write("\n")


if __name__ == "__main__":
    main()