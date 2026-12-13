#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
离线预览：用 numpy + PIL 写一个极小的 z-buffer 光栅器，把生成的 OBJ 渲成 PNG。

用途：几何检查不需要占用团结引擎实例（技术架构 7 的编辑器独占）。
输出：.box-agent-scratch/ebike-preview/preview-*.png（不入库）。

用法：python game/Tools/Ebike/preview_raster.py
"""
import os
import sys
import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
PROJECT = os.path.dirname(os.path.dirname(HERE))
ROOT = os.path.dirname(PROJECT)
MODEL_DIR = os.path.join(PROJECT, "Assets", "Models", "Ebike")
OUT_DIR = os.path.join(ROOT, ".box-agent-scratch", "ebike-preview")

W, H = 960, 640
LIGHT = np.array([-0.45, 0.80, -0.40])
LIGHT = LIGHT / np.linalg.norm(LIGHT)


def load_obj(path):
    verts, norms, faces = [], [], []
    with open(path, encoding="utf-8") as f:
        for line in f:
            if line.startswith("v "):
                verts.append([float(x) for x in line.split()[1:4]])
            elif line.startswith("vn "):
                norms.append([float(x) for x in line.split()[1:4]])
            elif line.startswith("f "):
                idx = [int(t.split("/")[0]) - 1 for t in line.split()[1:]]
                for k in range(1, len(idx) - 1):
                    faces.append((idx[0], idx[k], idx[k + 1]))
    return np.array(verts), np.array(norms), faces


def look_at(eye, target, up=(0, 1, 0)):
    eye = np.array(eye, float)
    target = np.array(target, float)
    f = target - eye
    f /= np.linalg.norm(f)
    r = np.cross(f, np.array(up, float))
    r /= np.linalg.norm(r)
    u = np.cross(r, f)
    return eye, r, u, f


def render(eye, target, fov_deg, out_png, clay=False):
    verts_all, norms_all, faces_all, cols = [], [], [], []
    manifest = os.path.join(MODEL_DIR, "manifest.json")
    import json
    mats = json.load(open(manifest, encoding="utf-8"))["materials"]
    for name in sorted(os.listdir(MODEL_DIR)):
        if not name.endswith(".obj"):
            continue
        key = name[:-4]
        mat = mats[manifest_mat_key(key)]
        col = np.array([0.58, 0.58, 0.60] if clay else mat["color"], float)
        v, n, fs = load_obj(os.path.join(MODEL_DIR, name))
        off = len(verts_all)
        verts_all.append(v)
        norms_all.append(n)
        for t in fs:
            faces_all.append((t[0] + off, t[1] + off, t[2] + off))
            cols.append(col)
    V = np.concatenate(verts_all)
    N = np.concatenate(norms_all)
    F = np.array(faces_all)
    C = np.array(cols)

    e, r, u, fw = look_at(eye, target)
    rel = V - e
    x = rel @ r
    y = rel @ u
    z = rel @ fw            # 相机前方为正
    fov = np.tan(np.radians(fov_deg) / 2)
    # 纵向 fov：横纵必须用同一 px/单位，否则画面会被纵向压扁
    px_per_unit = (H / 2.0) / fov
    with np.errstate(divide="ignore", invalid="ignore"):
        sx = (x / z) * px_per_unit + W / 2
        sy = -(y / z) * px_per_unit + H / 2
    sx = np.nan_to_num(sx, nan=-1e9, posinf=-1e9, neginf=-1e9)
    sy = np.nan_to_num(sy, nan=-1e9, posinf=-1e9, neginf=-1e9)

    zbuf = np.full((H, W), np.inf)
    img = np.zeros((H, W, 3), np.float32)
    img[:, :] = 0.16

    for i in range(len(F)):
        a, b, c = F[i]
        if z[a] <= 0.05 or z[b] <= 0.05 or z[c] <= 0.05:
            continue
        p = np.array([[sx[a], sy[a]], [sx[b], sy[b]], [sx[c], sy[c]]])
        x0 = max(int(np.floor(min(p[:, 0]))), 0)
        x1 = min(int(np.ceil(max(p[:, 0]))), W - 1)
        y0 = max(int(np.floor(min(p[:, 1]))), 0)
        y1 = min(int(np.ceil(max(p[:, 1]))), H - 1)
        if x1 < x0 or y1 < y0:
            continue
        xs, ys = np.meshgrid(np.arange(x0, x1 + 1), np.arange(y0, y1 + 1))
        d = ((p[1, 0] - p[0, 0]) * (p[2, 1] - p[0, 1]) -
             (p[2, 0] - p[0, 0]) * (p[1, 1] - p[0, 1]))
        if abs(d) < 1e-12:
            continue
        w1 = ((xs - p[0, 0]) * (p[2, 1] - p[0, 1]) -
              (p[2, 0] - p[0, 0]) * (ys - p[0, 1])) / d
        w2 = ((p[1, 0] - p[0, 0]) * (ys - p[0, 1]) -
              (xs - p[0, 0]) * (p[1, 1] - p[0, 1])) / d
        w0 = 1.0 - w1 - w2
        mask = (w0 >= 0) & (w1 >= 0) & (w2 >= 0)
        if not mask.any():
            continue
        invz = w0 / z[a] + w1 / z[b] + w2 / z[c]
        zz = 1.0 / np.where(np.abs(invz) < 1e-9, 1e-9, invz)
        region = zbuf[y0:y1 + 1, x0:x1 + 1]
        better = mask & (zz < region)
        if not better.any():
            continue
        nx = w0 * N[a][0] + w1 * N[b][0] + w2 * N[c][0]
        ny = w0 * N[a][1] + w1 * N[b][1] + w2 * N[c][1]
        nz = w0 * N[a][2] + w1 * N[b][2] + w2 * N[c][2]
        ln = np.sqrt(nx * nx + ny * ny + nz * nz)
        ln[ln < 1e-9] = 1
        diff = np.clip((nx * LIGHT[0] + ny * LIGHT[1] + nz * LIGHT[2]) / ln, 0, 1)
        shade = (0.45 + 0.55 * diff) if clay else (0.22 + 0.78 * diff)
        region[better] = zz[better]
        img[y0:y1 + 1, x0:x1 + 1][better] = C[i] * shade[better][:, None]
    Image.fromarray((np.clip(img, 0, 1) * 255).astype(np.uint8)).save(out_png)
    print("wrote", out_png)


def manifest_mat_key(part_name):
    """EB_Tire_F -> Tire ; EB_Light_Front -> LightFront"""
    mapping = {
        "EB_Body": "Body", "EB_Frame": "Frame", "EB_Steer": "Frame",
        "EB_Seat": "Seat", "EB_Tire_F": "Tire", "EB_Tire_R": "Tire",
        "EB_Rim_F": "Rim", "EB_Rim_R": "Rim",
        "EB_Light_Front": "LightFront", "EB_Light_Rear": "LightRear",
        "EB_Pedal": "Pedal", "EB_Fender": "Body",
    }
    return mapping[part_name]


if __name__ == "__main__":
    os.makedirs(OUT_DIR, exist_ok=True)
    shots = [
        ("front-right", (2.60, 1.05, -2.55), (0.0, 0.55, 0.02), 34),
        ("side", (3.70, 0.70, 0.05), (0.0, 0.55, 0.05), 32),
        ("rear-left", (-2.50, 1.05, 2.45), (0.0, 0.55, 0.05), 34),
    ]
    for name, eye, target, fov in shots:
        render(eye, target, fov, os.path.join(OUT_DIR, "preview-%s.png" % name))
        render(eye, target, fov, os.path.join(OUT_DIR, "clay-%s.png" % name), clay=True)
