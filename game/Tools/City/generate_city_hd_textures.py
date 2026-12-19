#!/usr/bin/env python3
"""P8.1c 城市高模贴图：1024 facade albedo+emission、人行道/地面铺装、树叶调色板、树皮。
输出到 game/Assets/Resources/City/，供 CityHighDetailEnhancer 在运行时替换原 256px 程序贴图。
用法：python generate_city_hd_textures.py [out_dir]
"""
import sys
from pathlib import Path
import numpy as np
from PIL import Image

ROOT = next(p for p in Path(__file__).resolve().parents if (p / "UI设计").exists())
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / "game" / "Assets" / "Resources" / "City"
OUT.mkdir(parents=True, exist_ok=True)


def h01(x):
    x = np.asarray(x, dtype=np.uint32)
    with np.errstate(over="ignore"):
        x = x ^ (x >> np.uint32(16))
        x = x * np.uint32(0x7feb352d)
        x = x ^ (x >> np.uint32(15))
        x = x * np.uint32(0x846ca68b)
        x = x ^ (x >> np.uint32(16))
    return (x & np.uint32(0x00FFFFFF)).astype(np.float32) / 16777216.0


def cell_hash(cx, cy, seed):
    return h01((cx.astype(np.int64) * 73856093 + cy.astype(np.int64) * 19349663 + seed * 83492791).astype(np.uint32))


def clamp01(x):
    return np.clip(x, 0.0, 1.0)


def sstep(a, b, x):
    t = clamp01((x - a) / (b - a))
    return t * t * (3.0 - 2.0 * t)


def mix(a, b, t):
    t = np.asarray(t, dtype=np.float32)
    if t.ndim == 2:
        t = t[..., None]
    return a * (1.0 - t) + b * t


def rgb(r, g, b):
    return np.array([r, g, b], dtype=np.float32)


def grid(W, H, cols, rows):
    x = np.arange(W, dtype=np.float32)[None, :] + 0.5
    yb = (H - 1 - np.arange(H, dtype=np.float32))[:, None] + 0.5  # bottom-up
    xx = np.broadcast_to(x, (H, W))
    yy = np.broadcast_to(yb, (H, W))
    cw = W / cols
    ch = H / rows
    cxf = xx / cw
    cyf = yy / ch
    cx = np.clip(np.floor(cxf).astype(np.int32), 0, cols - 1)
    cy = np.clip(np.floor(cyf).astype(np.int32), 0, rows - 1)
    fx = cxf - np.floor(cxf)
    fy = cyf - np.floor(cyf)
    return xx, yy, cx, cy, fx, fy


def pixel_noise(W, H, seed):
    x = np.arange(W, dtype=np.int64)[None, :]
    y = np.arange(H, dtype=np.int64)[:, None]
    return h01((x * 374761393 + y * 668265263 + seed * 1442695041).astype(np.uint32)) * 2.0 - 1.0


def save_png(arr_bottomup, name):
    arr = np.clip(arr_bottomup, 0, 255).astype(np.uint8)
    mode = "RGBA" if arr.ndim == 3 and arr.shape[2] == 4 else "RGB"
    img = Image.fromarray(np.flipud(arr), mode)
    p = OUT / name
    img.save(p)
    print("wrote", p.name, img.size, arr.shape, p.stat().st_size)


# ----------------------------------------------------------------------------
# Facade textures: 1024x1024, 8 cols x 6 rows = 12m x 12m module (same UV grid as old 256px).
# Returns (albedo(H,W,3), emission(H,W,3)) bottom-up arrays.
# ----------------------------------------------------------------------------
def facade_tower(seed=7331):
    W = H = 1024
    xx, yy, cx, cy, fx, fy = grid(W, H, 8, 6)
    r1 = cell_hash(cx, cy, seed)
    r2 = cell_hash(cx, cy, seed + 11)
    r3 = cell_hash(cx, cy, seed + 29)
    n = pixel_noise(W, H, seed)
    drift = np.clip(0.5 + 0.5 * np.sin(xx * 0.021 + yy * 0.013 + seed * 0.1), 0, 1)

    # 幕墙框架：浅色铝板立柱 + 深色内凹墙面
    wall = rgb(112, 122, 138)
    wall = wall[None, None, :] * (0.92 + 0.16 * r1[..., None])
    pil = np.maximum(sstep(0.052, 0.0, fx), sstep(0.948, 1.0, fx))
    wall = mix(wall, rgb(142, 150, 162)[None, None, :], pil * 0.85)
    # 层间窗槛墙（spandrel）暗带
    spand = sstep(0.205, 0.185, fy) * sstep(0.06, 0.10, fy)
    wall = wall * (1.0 - 0.18 * spand[..., None])
    seam = ((fx < 0.016) | (fx > 0.984) | (fy < 0.012) | (fy > 0.988)).astype(np.float32)
    wall = wall * (1.0 - 0.45 * seam[..., None])
    wall = wall + (n * 5.0)[..., None]

    # 窗洞
    in_x = sstep(0.170, 0.184, fx) * sstep(0.830, 0.816, fx)
    in_y = sstep(0.225, 0.242, fy) * sstep(0.815, 0.798, fy)
    open_m = in_x * in_y
    # 窗框/横档/竖梃
    frame = np.maximum(np.maximum(sstep(0.184, 0.170, fx), sstep(0.816, 0.830, fx)),
                       np.maximum(sstep(0.242, 0.225, fy), sstep(0.798, 0.815, fy)))
    frame_m = frame * (1.0 - 0.70 * ((fx < 0.12) | (fx > 0.88)) * 0.0)  # keep full border
    frame_m = np.clip(frame_m, 0, 1) * sstep(0.16, 0.19, fx) * sstep(0.84, 0.81, fx) * sstep(0.20, 0.235, fy) * sstep(0.84, 0.805, fy)
    # frame_m covers ring between 0.17..0.20 approx; construct explicit ring:
    outer = sstep(0.160, 0.176, fx) * sstep(0.840, 0.824, fx) * sstep(0.212, 0.230, fy) * sstep(0.828, 0.810, fy)
    ring = np.clip(outer - open_m, 0, 1)
    mull_v = (sstep(0.488, 0.496, fx) * sstep(0.512, 0.504, fx)) * open_m
    mull_h = (sstep(0.630, 0.638, fy) * sstep(0.654, 0.646, fy)) * open_m
    mull = np.clip(mull_v + mull_h, 0, 1)
    glass_m = np.clip(open_m - mull, 0, 1)

    # 玻璃：天空反射渐变 + 斜向高光
    gy = (fy - 0.225) / (0.815 - 0.225)
    sky = mix(rgb(34, 48, 66)[None, None, :] * np.ones((H, W, 1), np.float32),
              rgb(122, 156, 196)[None, None, :] * np.ones((H, W, 1), np.float32), gy * gy)
    refl = clamp01(1.0 - np.abs(fx + gy * 0.42 - 0.62) * 4.2) * 0.22
    glass = sky + refl[..., None] * rgb(150, 180, 210)[None, None, :]
    glass = glass * (0.86 + 0.20 * r2[..., None])

    lit = (r1 > 0.72).astype(np.float32) * open_m
    warm = (r3 > 0.45).astype(np.float32)
    cool_lo = rgb(198, 222, 248)
    warm_lo = rgb(252, 222, 164)
    lo = cool_lo[None, None, :] * (1 - warm[..., None]) + warm_lo[None, None, :] * warm[..., None]
    interior = lo * (0.78 + 0.22 * gy[..., None])
    # 顶部灯带
    ceil = sstep(0.72, 0.80, fy) * open_m
    interior = interior + ceil[..., None] * 40.0
    # 百叶/工位剪影
    blinds = ((np.sin(fy * 210.0) > 0.3) & (r2 > 0.55)).astype(np.float32) * 0.10
    interior = interior * (1.0 - blinds[..., None])
    desks = sstep(0.40, 0.36, gy) * (0.55 + 0.35 * r3) * open_m
    interior = interior * (1.0 - 0.38 * desks[..., None])

    albedo = wall.copy()
    albedo = mix(albedo, glass, glass_m * 0.96)
    albedo = mix(albedo, interior, lit * glass_m * 0.92)
    albedo = mix(albedo, rgb(36, 42, 52)[None, None, :], np.clip(ring + mull, 0, 1) * 0.95)
    # 窗台亮边 + 窗下阴影
    sill = sstep(0.205, 0.218, fy) * sstep(0.236, 0.224, fy) * sstep(0.155, 0.170, fx) * sstep(0.845, 0.830, fx)
    albedo = mix(albedo, rgb(168, 174, 184)[None, None, :], sill * 0.85)
    shadow = sstep(0.185, 0.205, fy) * sstep(0.236, 0.220, fy) * open_m
    albedo = albedo * (1.0 - 0.22 * shadow[..., None])
    # 轻度污渍
    stain = clamp01(drift * 0.5 + 0.5) * (1.0 - open_m) * 0.10
    albedo = albedo * (1.0 - stain[..., None])

    emission = np.zeros((H, W, 3), np.float32)
    emission = emission + lit[..., None] * glass_m[..., None] * (interior * 0.86)
    return albedo, emission


def facade_residential(seed=4519):
    W = H = 1024
    xx, yy, cx, cy, fx, fy = grid(W, H, 8, 6)
    r1 = cell_hash(cx, cy, seed)
    r2 = cell_hash(cx, cy, seed + 17)
    r3 = cell_hash(cx, cy, seed + 41)
    r4 = cell_hash(cx, cy, seed + 73)
    n = pixel_noise(W, H, seed)
    n2 = pixel_noise(W, H, seed + 5)

    wall_col = mix(rgb(168, 148, 126)[None, None, :] * np.ones((H, W, 1), np.float32),
                   rgb(184, 164, 140)[None, None, :] * np.ones((H, W, 1), np.float32),
                   (0.35 + 0.5 * r2)[..., None])
    wall = wall_col + (n * 7.0 + n2 * 4.0)[..., None]
    # 小面砖勾缝（横向 0.25m / 竖向 0.5m 隐喻）
    tile_h = (np.abs(((fy * 48.0) % 1.0) - 0.5) > 0.46).astype(np.float32)
    tile_v = (np.abs(((fx * 24.0 + (cy % 2) * 0.5) % 1.0) - 0.5) > 0.47).astype(np.float32)
    wall = wall * (1.0 - 0.10 * np.maximum(tile_h, tile_v)[..., None])
    # 层间腰线
    belt = sstep(0.048, 0.058, fy) * sstep(0.086, 0.074, fy)
    belt_sh = sstep(0.022, 0.040, fy) * sstep(0.058, 0.046, fy)
    wall = mix(wall, rgb(198, 182, 160)[None, None, :], belt * 0.8)
    wall = wall * (1.0 - 0.20 * belt_sh[..., None])
    # 竖向壁柱
    pil = np.maximum(sstep(0.035, 0.0, fx), sstep(0.965, 1.0, fx))
    wall = mix(wall, rgb(190, 174, 152)[None, None, :], pil * 0.55)
    psh = np.maximum(sstep(0.075, 0.035, fx) * sstep(0.035, 0.0, fx) * 0,
                      0)
    wall = wall * (1.0 - 0.14 * (sstep(0.10, 0.045, fx) * sstep(0.035, 0.10, fx))[..., None])

    # 窗洞与窗套
    win_x0, win_x1, win_y0, win_y1 = 0.245, 0.755, 0.265, 0.790
    sur = sstep(0.200, 0.220, fx) * sstep(0.800, 0.780, fx) * sstep(0.225, 0.245, fy) * sstep(0.835, 0.812, fy)
    albedo = mix(wall, rgb(210, 194, 172)[None, None, :], sur * 0.75)
    in_x = sstep(win_x0, win_x0 + 0.015, fx) * sstep(win_x1, win_x1 - 0.015, fx)
    in_y = sstep(win_y0, win_y0 + 0.015, fy) * sstep(win_y1, win_y1 - 0.015, fy)
    open_m = in_x * in_y
    gx = clamp01((fx - win_x0) / (win_x1 - win_x0))
    gy = clamp01((fy - win_y0) / (win_y1 - win_y0))

    frame_b = np.maximum(np.maximum(sstep(0.035, 0.0, gx), sstep(0.965, 1.0, gx)),
                         np.maximum(sstep(0.030, 0.0, gy), sstep(0.970, 1.0, gy)))
    frame_m = open_m * (frame_b > 0.5).astype(np.float32)
    # 中梃（两扇窗）
    mull = open_m * ((np.abs(gx - 0.5) < 0.028).astype(np.float32) + (np.abs(gy - 0.70) < 0.020).astype(np.float32))
    mull = np.clip(mull, 0, 1)
    glass_m = np.clip(open_m - frame_m - mull, 0, 1)

    # 普通玻璃
    glass = mix(rgb(26, 40, 48)[None, None, :] * np.ones((H, W, 1), np.float32),
                rgb(78, 108, 120)[None, None, :] * np.ones((H, W, 1), np.float32), gy * gy)
    glass = glass * (0.82 + 0.25 * r3[..., None])
    # 窗帘（部分窗）
    curtain_cell = r2 > 0.42
    side_curt = curtain_cell.astype(np.float32) * (sstep(0.36, 0.22, gx) * 0.85 + sstep(0.64, 0.78, gx) * 0.85)
    fold = 0.86 + 0.14 * np.sin(gx * 70.0 + r3 * 6.0)
    curt_col = mix(rgb(214, 200, 178)[None, None, :] * np.ones((H, W, 1), np.float32),
                   rgb(176, 150, 132)[None, None, :] * np.ones((H, W, 1), np.float32), (r4 > 0.5)[..., None])
    glass = mix(glass, curt_col * fold[..., None], side_curt * glass_m)
    # 防盗网（部分窗）
    grille_cell = r4 > 0.46
    bars = (((fx * 26.0) % 1.0 < 0.10) | ((fy * 34.0) % 1.0 < 0.085)).astype(np.float32) * grille_cell.astype(np.float32)
    bars_m = clamp01(bars * open_m)
    # 亮灯内饰
    lit = (r1 > 0.62).astype(np.float32) * open_m
    warm = (r3 > 0.28).astype(np.float32)
    lo = mix(rgb(206, 226, 244)[None, None, :] * np.ones((H, W, 1), np.float32),
             rgb(255, 205, 128)[None, None, :] * np.ones((H, W, 1), np.float32), warm[..., None])
    interior = lo * (0.62 + 0.38 * gy[..., None])
    interior = interior + sstep(0.76, 0.86, gy)[..., None] * 34.0
    # 窗帘在亮灯下的剪影
    silhouette = curtain_cell.astype(np.float32) * (sstep(0.34, 0.20, gx) + sstep(0.66, 0.80, gx))
    silhouette = np.clip(silhouette, 0, 1) * 0.42
    interior = interior * (1.0 - silhouette[..., None])
    # 电视/家具暗块
    furn = (gy < 0.34).astype(np.float32) * (0.5 + 0.5 * r2)
    interior = interior * (1.0 - 0.26 * furn[..., None])

    albedo = mix(albedo, glass, glass_m)
    albedo = mix(albedo, interior, lit * glass_m * 0.93)
    albedo = mix(albedo, rgb(58, 50, 44)[None, None, :], np.clip(frame_m + mull, 0, 1) * 0.95)
    albedo = mix(albedo, rgb(150, 154, 150)[None, None, :], bars_m * 0.80)

    # 窗台 + 下方阴影/水渍
    sill = sstep(win_y0 - 0.025, win_y0 - 0.012, fy) * sstep(win_y0 + 0.004, win_y0 - 0.008, fy) \
        * sstep(win_x0 - 0.03, win_x0 - 0.01, fx) * sstep(win_x1 + 0.03, win_x1 + 0.01, fx)
    albedo = mix(albedo, rgb(190, 176, 156)[None, None, :], sill * 0.85)
    drip = (sstep(win_y0 - 0.10, win_y0 - 0.035, fy) * sstep(win_y0 - 0.025, win_y0 - 0.06, fy)) \
        * sstep(win_x0, win_x0 + 0.05, fx) * sstep(win_x1, win_x1 - 0.05, fx) \
        * clamp01(0.45 + 0.55 * n2) * r3
    albedo = albedo * (1.0 - 0.16 * drip[..., None])

    # 空调外机（部分开间，窗右下）
    ac_cell = (r4 < 0.34).astype(np.float32)
    ac_x0, ac_x1, ac_y0, ac_y1 = 0.735, 0.935, 0.125, 0.285
    ac_box = sstep(ac_x0, ac_x0 + 0.006, fx) * sstep(ac_x1, ac_x1 - 0.006, fx) \
        * sstep(ac_y0, ac_y0 + 0.007, fy) * sstep(ac_y1, ac_y1 - 0.007, fy)
    ac_cellm = ac_box * ac_cell
    ac_border = ac_box - (sstep(ac_x0 + 0.02, ac_x0 + 0.03, fx) * sstep(ac_x1 - 0.02, ac_x1 - 0.03, fx)
                          * sstep(ac_y0 + 0.02, ac_y0 + 0.03, fy) * sstep(ac_y1 - 0.02, ac_y1 - 0.03, fy))
    ac_border = np.clip(ac_border, 0, 1)
    ac_grille = ((np.sin(fy * 190.0) > 0.15) & (fx > ac_x0 + 0.04) & (fx < ac_x1 - 0.04)
                 & (fy > ac_y0 + 0.04) & (fy < ac_y1 - 0.04)).astype(np.float32)
    ac_col = mix(rgb(202, 200, 190)[None, None, :] * np.ones((H, W, 1), np.float32),
                 rgb(128, 128, 122)[None, None, :] * np.ones((H, W, 1), np.float32), ac_grille[..., None] * 0.75)
    albedo = mix(albedo, ac_col, ac_cellm * 0.96)
    albedo = mix(albedo, rgb(82, 82, 78)[None, None, :], ac_border * ac_cell * 0.75)
    ac_sh = sstep(ac_y0 - 0.035, ac_y0 - 0.005, fy) * sstep(ac_y0 + 0.02, ac_y0 - 0.01, fy) * ac_box * ac_cell
    albedo = albedo * (1.0 - 0.30 * ac_sh[..., None])

    emission = np.zeros((H, W, 3), np.float32)
    emission = emission + lit[..., None] * glass_m[..., None] * (interior * 0.88)
    # 窗帘透光微微发亮
    emission = emission + (lit * glass_m * side_curt * 0.25)[..., None] * rgb(255, 190, 120)[None, None, :]
    return albedo, emission


def facade_commercial(seed=9973):
    W = H = 1024
    xx, yy, cx, cy, fx, fy = grid(W, H, 8, 6)
    r1 = cell_hash(cx, cy, seed)
    r2 = cell_hash(cx, cy, seed + 19)
    r3 = cell_hash(cx, cy, seed + 47)
    r4 = cell_hash(cx, cy, seed + 97)
    n = pixel_noise(W, H, seed)
    n2 = pixel_noise(W, H, seed + 7)

    wall = mix(rgb(108, 96, 88)[None, None, :] * np.ones((H, W, 1), np.float32),
               rgb(126, 112, 100)[None, None, :] * np.ones((H, W, 1), np.float32), (0.3 + 0.7 * r2)[..., None])
    wall = wall + (n * 6.0)[..., None]
    # 石材干挂分缝
    seams = ((fx < 0.018) | (fx > 0.982) | (np.abs(fy - 0.5) < 0.012) | (fy < 0.018) | (fy > 0.982)).astype(np.float32)
    wall = wall * (1.0 - 0.38 * seams[..., None])
    # 竖向壁柱
    pil = np.maximum(sstep(0.04, 0.0, fx), sstep(0.96, 1.0, fx))
    wall = mix(wall, rgb(146, 132, 118)[None, None, :], pil * 0.6)

    # 大玻璃窗
    win_x0, win_x1, win_y0, win_y1 = 0.105, 0.895, 0.205, 0.770
    outer = sstep(win_x0 - 0.022, win_x0, fx) * sstep(win_x1 + 0.022, win_x1, fx) \
        * sstep(win_y0 - 0.020, win_y0, fy) * sstep(win_y1 + 0.020, win_y1, fy)
    in_x = sstep(win_x0, win_x0 + 0.016, fx) * sstep(win_x1, win_x1 - 0.016, fx)
    in_y = sstep(win_y0, win_y0 + 0.016, fy) * sstep(win_y1, win_y1 - 0.016, fy)
    open_m = in_x * in_y
    ring = np.clip(outer - open_m, 0, 1)
    gx = clamp01((fx - win_x0) / (win_x1 - win_x0))
    gy = clamp01((fy - win_y0) / (win_y1 - win_y0))
    frame_b = np.maximum(np.maximum(sstep(0.026, 0.0, gx), sstep(0.974, 1.0, gx)),
                         np.maximum(sstep(0.024, 0.0, gy), sstep(0.976, 1.0, gy)))
    frame_m = open_m * (frame_b > 0.5)
    mull = open_m * (((np.abs(gx - 0.5) < 0.018) | (np.abs(gx - 0.25) < 0.012) | (np.abs(gx - 0.75) < 0.012)
                      | (np.abs(gy - 0.66) < 0.014)).astype(np.float32))
    mull = np.clip(mull, 0, 1)
    glass_m = np.clip(open_m - frame_m - mull, 0, 1)

    glass = mix(rgb(28, 38, 44)[None, None, :] * np.ones((H, W, 1), np.float32),
                rgb(92, 114, 128)[None, None, :] * np.ones((H, W, 1), np.float32), gy * gy)
    refl = clamp01(1.0 - np.abs(fx - 0.35 - gy * 0.15) * 3.5) * 0.18
    glass = glass + refl[..., None] * rgb(170, 188, 202)[None, None, :]
    glass = glass * (0.84 + 0.22 * r3[..., None])

    lit = (r1 > 0.52).astype(np.float32) * open_m
    warm = (r4 > 0.36).astype(np.float32)
    lo = mix(rgb(214, 232, 244)[None, None, :] * np.ones((H, W, 1), np.float32),
             rgb(255, 214, 150)[None, None, :] * np.ones((H, W, 1), np.float32), warm[..., None])
    interior = lo * (0.66 + 0.34 * gy[..., None])
    # 天花灯带 + 货架层板
    interior = interior + sstep(0.80, 0.88, gy)[..., None] * 42.0
    shelf = ((np.abs(gy - 0.24) < 0.035) | (np.abs(gy - 0.44) < 0.035)).astype(np.float32)
    interior = interior * (1.0 - 0.30 * shelf[..., None])
    # 货架商品色块
    prod = ((np.sin(gx * 90.0 + r2 * 4.0) > 0.35) & (gy > 0.10) & (gy < 0.56)).astype(np.float32)
    pcol = mix(rgb(200, 120, 80)[None, None, :] * np.ones((H, W, 1), np.float32),
               rgb(110, 160, 130)[None, None, :] * np.ones((H, W, 1), np.float32), (r3 > 0.5)[..., None])
    interior = mix(interior, pcol * 0.72, prod * 0.24)

    albedo = wall.copy()
    albedo = mix(albedo, rgb(196, 180, 160)[None, None, :], outer * 0.35)
    albedo = mix(albedo, glass, glass_m * 0.96)
    albedo = mix(albedo, interior, lit * glass_m * 0.93)
    albedo = mix(albedo, rgb(40, 42, 46)[None, None, :], np.clip(ring + frame_m + mull, 0, 1) * 0.95)

    # 窗上招牌条（部分开间彩色条幅）
    band = sstep(0.815, 0.830, fy) * sstep(0.925, 0.910, fy) * sstep(0.13, 0.16, fx) * sstep(0.87, 0.84, fx)
    sign_on = (r2 > 0.55).astype(np.float32)
    sign_cols = [rgb(146, 60, 44), rgb(36, 104, 100), rgb(172, 118, 44), rgb(40, 74, 122)]
    sc = np.zeros((H, W, 3), np.float32)
    for i, c in enumerate(sign_cols):
        sc = np.where((np.abs(r4 - (i + 0.5) / 4.0) < 0.125)[..., None], c[None, None, :], sc)
    sc = np.where((r4 < 0.125)[..., None], sign_cols[0][None, None, :], sc)
    sc = np.where(((r4 >= 0.125) & (r4 < 0.375))[..., None], sign_cols[1][None, None, :], sc)
    sc = np.where(((r4 >= 0.375) & (r4 < 0.625))[..., None], sign_cols[2][None, None, :], sc)
    sc = np.where(((r4 >= 0.625) & (r4 < 0.875))[..., None], sign_cols[3][None, None, :], sc)
    sc = np.where((r4 >= 0.875)[..., None], sign_cols[0][None, None, :], sc)
    # 条幅内假装灯光招牌亮条
    letters = (((fx * 30.0) % 1.0 < 0.55) & (fy > 0.845) & (fy < 0.900)).astype(np.float32) * 0.85
    sc_lit = mix(sc, rgb(248, 232, 200)[None, None, :], letters)
    albedo = mix(albedo, sc_lit, band * sign_on * 0.92)
    # 少量条幅自发光
    emit_band = band * sign_on * (r4 > 0.30)

    # 窗台/落水管污渍
    sill = sstep(win_y0 - 0.03, win_y0 - 0.012, fy) * sstep(win_y0 + 0.004, win_y0 - 0.01, fy) \
        * sstep(win_x0 - 0.04, win_x0 - 0.01, fx) * sstep(win_x1 + 0.04, win_x1 + 0.01, fx)
    albedo = mix(albedo, rgb(176, 164, 148)[None, None, :], sill * 0.85)
    streak = sstep(win_y0 - 0.19, win_y0 - 0.04, fy) * sstep(win_y0 - 0.01, win_y0 - 0.08, fy) \
        * clamp01(0.3 + 0.7 * n2) * (0.4 + 0.6 * r3)
    albedo = albedo * (1.0 - 0.16 * streak[..., None])

    emission = np.zeros((H, W, 3), np.float32)
    emission = emission + lit[..., None] * glass_m[..., None] * (interior * 0.88)
    emission = emission + emit_band[..., None] * (sc_lit * 0.50)
    return albedo, emission


def make_pavement_walk(seed=3779):
    """512x1024; U(512) 沿路线每 3m 重复 4 块 0.75m；V(1024) 横跨 11.5m 人行道 15 排。"""
    W, H = 512, 1024
    xx, yy, cx, cy, fx, fy = grid(W, H, 4, 15)
    r = cell_hash(cx, cy, seed)
    r2 = cell_hash(cx, cy, seed + 13)
    n = pixel_noise(W, H, seed)
    base = rgb(154, 146, 134)
    col = base[None, None, :] * (0.88 + 0.22 * r[..., None])
    # 每块石板内部颗粒
    col = col + (n * 8.0 + pixel_noise(W, H, seed + 3) * 5.0)[..., None]
    # 倒角：上/左亮，下/右暗
    edge = 0.055
    light_l = sstep(edge, 0.0, fx) * 0.16
    light_b = sstep(edge, 0.0, 1.0 - fy) * 0.10
    dark_r = sstep(1 - edge, 1.0, fx) * 0.18
    dark_t = sstep(1 - edge, 1.0, fy) * 0.16
    col = col * (1.0 + light_l + light_b - dark_r - dark_t)[..., None]
    # 缝
    seam = ((fx < 0.030) | (fx > 0.970) | (fy < 0.070) | (fy > 0.930)).astype(np.float32)
    col = mix(col, rgb(92, 86, 78)[None, None, :] * np.ones((H, W, 1), np.float32), seam * 0.85)
    # 污渍与潮湿深斑
    patch = clamp01(pixel_noise(W, H, seed + 71) * 1.4 - 0.15) * 0.24
    col = col * (1.0 - patch[..., None])
    # 靠路缘一排（v=1 → 顶部行 cy=14；fy 大处）做深一点的收边石
    edge_row = sstep(0.955, 0.99, (yy / H))
    col = mix(col, rgb(126, 120, 110)[None, None, :] * np.ones((H, W, 1), np.float32), edge_row * 0.55)
    return col


def make_pavement_ground(seed=2111):
    W = H = 512
    xx, yy, cx, cy, fx, fy = grid(W, H, 8, 8)
    r = cell_hash(cx, cy, seed)
    n = pixel_noise(W, H, seed)
    col = rgb(118, 110, 98)[None, None, :] * (0.86 + 0.26 * r[..., None])
    col = col + (n * 9.0 + pixel_noise(W, H, seed + 9) * 6.0)[..., None]
    seam = ((fx < 0.025) | (fx > 0.975) | (fy < 0.025) | (fy > 0.975)).astype(np.float32)
    col = mix(col, rgb(74, 68, 60)[None, None, :] * np.ones((H, W, 1), np.float32), seam * 0.8)
    patch = clamp01(pixel_noise(W, H, seed + 31) * 1.3 - 0.1) * 0.22
    col = col * (1.0 - patch[..., None])
    return col


def make_leaf_palette(seed=131):
    W, H = 128, 128
    yy, xx = np.mgrid[0:H, 0:W].astype(np.float32)
    xx = xx + 0.5
    yb = (H - 1 - yy) + 0.5  # bottom-up band index 0..3
    band = np.clip(np.floor(yb / (H / 4.0)).astype(np.int32), 0, 3)
    v = (yb % (H / 4.0)) / (H / 4.0)
    u = xx / W
    cols = [rgb(58, 104, 38), rgb(44, 86, 30), rgb(74, 124, 44), rgb(52, 98, 34)]
    out = np.zeros((H, W, 3), np.float32)
    for i, c in enumerate(cols):
        out[band == i] = c[None, :]
    # 中脉亮、边暗、侧脉细纹
    mid = sstep(0.12, 0.0, np.abs(u - 0.5))
    out = out * (0.78 + 0.34 * mid[..., None])
    veins = (np.sin((v * 6.0 + np.abs(u - 0.5) * 5.0) * np.pi * 2.0) > 0.72).astype(np.float32) * 0.10
    out = out * (1.0 + veins[..., None] - 0.08 * sstep(0.42, 0.5, np.abs(u - 0.5))[..., None])
    out = out + (pixel_noise(W, H, seed) * 5.0)[..., None]
    # 叶尖/叶基略亮
    tip = sstep(0.75, 1.0, v) * 0.10
    out = out * (1.0 + tip[..., None])
    # 叶形 alpha（供 URP Lit AlphaClip 使用）：菱形 UV 内切出两端收尖、中部饱满的叶片轮廓。
    # RGB 在轮廓外保持满色，避免 mipmap 采样时边缘发黑。
    half = 0.465 * np.power(np.clip(np.sin(np.clip(v, 0.0, 1.0) * np.pi), 0.0, 1.0), 0.62)
    edge = clamp01((half - np.abs(u - 0.5)) / 0.035 + 0.5)
    alpha = sstep(0.35, 0.65, edge) * 255.0
    return np.concatenate([out, alpha[..., None]], axis=2)


def make_bark(seed=173):
    W, H = 128, 256
    xx, yy = np.meshgrid(np.arange(W, dtype=np.float32) + 0.5, (H - 1 - np.arange(H, dtype=np.float32) + 0.5))
    n = pixel_noise(W, H, seed)
    # 竖向沟纹：不同频率正弦 + 噪声
    groove = (np.sin(xx * 0.34 + np.sin(yy * 0.045) * 1.8) * 0.5 + 0.5)
    groove2 = (np.sin(xx * 0.71 + yy * 0.012) * 0.5 + 0.5)
    g = groove * 0.6 + groove2 * 0.4
    base = rgb(84, 62, 40)
    col = base[None, None, :] * (0.62 + 0.55 * g[..., None]) + (n * 7.0)[..., None]
    lichen = clamp01(pixel_noise(W, H, seed + 11) - 0.35) * 0.35
    col = mix(col, rgb(114, 108, 86)[None, None, :] * np.ones((H, W, 1), np.float32), lichen)
    return col


def main():
    for name, fn in (("tower", facade_tower), ("residential", facade_residential), ("commercial", facade_commercial)):
        alb, emi = fn()
        save_png(alb, f"city_facade_{name}_albedo.png")
        save_png(emi, f"city_facade_{name}_emission.png")
    save_png(make_pavement_walk(), "city_pavement_walk.png")
    save_png(make_pavement_ground(), "city_pavement_ground.png")
    save_png(make_leaf_palette(), "city_leaf_palette.png")
    save_png(make_bark(), "city_bark.png")


if __name__ == "__main__":
    main()