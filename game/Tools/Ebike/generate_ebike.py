#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
主角电鸡（新国标电动自行车）3D 资产生成器 —— 自制程序化几何。

来源与许可
    来源：本项目自有代码程序化生成（无外部模型、无外部贴图、无 AI 生成素材）。
    许可：与本仓库同授权；可商用、可再分发（仓库公开 LICENSE 口径）。
    成本：0 元，无账号、无云服务、无第三方资产。

为什么不用现成 3D 资产
    1) CC0 库里没有「深圳电鸡」：Quaternius / 100 Avatars 只有人形与写实车辆，
       没有踏板式电动自行车；硬套会破坏美术方向基准 v0.7 的车型设定；
    2) TRELLIS.2 需 GPU 与账号，本机无独显（需求 11.14），Kaggle 账号未登录；
    3) 程序化几何是本项目既定路线（技术架构 6.1 / M1 方案 §4.1），且可一条命令重建，
       符合「每一步都有可执行证据」。

输出
    game/Assets/Models/Ebike/*.obj        —— 会被团结引擎 ModelImporter 真实导入
    game/Assets/Models/Ebike/manifest.json —— 部件、材质、三角形数与包围盒
    game/Tools/Ebike/manifest.json         —— 同一份清单的工程侧副本

坐标约定（对齐需求 12.7 门禁）
    单位米；原点在底部中心（地面 y=0）；朝向 -Z 为前；X 为左右；Y 为上。

用法
    python game/Tools/Ebike/generate_ebike.py
"""

import json
import math
import os

# ---------------------------------------------------------------------------
# 尺寸常量（米）——新国标电动自行车量级
# ---------------------------------------------------------------------------
WHEEL_R = 0.240          # 车轮外半径（含胎）
TIRE_TUBE_R = 0.028      # 胎截面半径 → 胎宽约 0.056
RIM_R = 0.196            # 轮辋半径
AXLE_Y = WHEEL_R         # 轴心高度 = 车轮半径（车落地）
FRONT_Z = -0.600         # 前轴位置（-Z 为前）
REAR_Z = 0.600           # 后轴位置
HUB_R = 0.035
HUB_HALF_LEN = 0.050

MAT_BODY = "Body"        # 哑光灰车身（主角设定）
MAT_FRAME = "Frame"      # 金属车架
MAT_SEAT = "Seat"        # 黑色坐垫
MAT_TIRE = "Tire"        # 橡胶胎
MAT_RIM = "Rim"          # 轮辋 / 轮毂
MAT_LIGHT_F = "LightFront"
MAT_LIGHT_R = "LightRear"
MAT_PEDAL = "Pedal"

MATERIALS = {
    MAT_BODY:   {"color": [0.42, 0.44, 0.46], "metallic": 0.0, "smoothness": 0.35},
    MAT_FRAME:  {"color": [0.62, 0.63, 0.65], "metallic": 0.85, "smoothness": 0.55},
    MAT_SEAT:   {"color": [0.035, 0.035, 0.04], "metallic": 0.0, "smoothness": 0.45},
    MAT_TIRE:   {"color": [0.028, 0.028, 0.030], "metallic": 0.0, "smoothness": 0.20},
    MAT_RIM:    {"color": [0.70, 0.71, 0.73], "metallic": 0.90, "smoothness": 0.65},
    MAT_LIGHT_F: {"color": [1.0, 0.94, 0.82], "metallic": 0.0, "smoothness": 0.80,
                  "emission": [1.0, 0.92, 0.78], "emissionIntensity": 3.0},
    MAT_LIGHT_R: {"color": [0.55, 0.05, 0.04], "metallic": 0.0, "smoothness": 0.60,
                  "emission": [1.0, 0.10, 0.06], "emissionIntensity": 2.0},
    MAT_PEDAL:  {"color": [0.18, 0.18, 0.20], "metallic": 0.60, "smoothness": 0.40},
}


# ---------------------------------------------------------------------------
# 基础图元
# ---------------------------------------------------------------------------
class Prim:
    """一个图元：顶点 / 法线 / UV / 三角面（局部索引）。"""

    def __init__(self, verts, norms, uvs, faces):
        self.verts = verts
        self.norms = norms
        self.uvs = uvs
        self.faces = faces


def _norm(v):
    x, y, z = v
    m = math.sqrt(x * x + y * y + z * z)
    return (0.0, 0.0, 0.0) if m < 1e-9 else (x / m, y / m, z / m)


def box(cx, cy, cz, sx, sy, sz, taper=1.0):
    """长方体（可上小下大的锥台）。size = (X, Y, Z) 全尺寸。"""
    hb_x, hb_z = sx / 2.0, sz / 2.0
    ht_x, ht_z = hb_x * taper, hb_z * taper
    y0, y1 = cy - sy / 2.0, cy + sy / 2.0
    b = [(cx - hb_x, y0, cz - hb_z), (cx + hb_x, y0, cz - hb_z),
         (cx + hb_x, y0, cz + hb_z), (cx - hb_x, y0, cz + hb_z)]
    t = [(cx - ht_x, y1, cz - ht_z), (cx + ht_x, y1, cz - ht_z),
         (cx + ht_x, y1, cz + ht_z), (cx - ht_x, y1, cz + ht_z)]
    quads = [
        (0, 1, 2, 3),   # 底
        (4, 7, 6, 5),   # 顶
        (0, 4, 5, 1),   # -Z
        (1, 5, 6, 2),   # +X
        (2, 6, 7, 3),   # +Z
        (3, 7, 4, 0),   # -X
    ]
    uv_local = [(0, 0), (1, 0), (1, 1), (0, 1)]
    verts, norms, uvs, faces = [], [], [], []
    for q in quads:
        p = [(b if idx < 4 else t)[idx if idx < 4 else idx - 4] for idx in q]
        e1 = (p[1][0] - p[0][0], p[1][1] - p[0][1], p[1][2] - p[0][2])
        e2 = (p[2][0] - p[0][0], p[2][1] - p[0][1], p[2][2] - p[0][2])
        n = _norm((e1[1] * e2[2] - e1[2] * e2[1],
                   e1[2] * e2[0] - e1[0] * e2[2],
                   e1[0] * e2[1] - e1[1] * e2[0]))
        base = len(verts)
        for k in range(4):
            verts.append(p[k])
            norms.append(n)
            uvs.append(uv_local[k])
        faces.append((base, base + 1, base + 2, base + 3))
    return Prim(verts, norms, uvs, faces)


def cylinder(p0, p1, r, seg=16, caps=True):
    """任意方向的圆柱。"""
    ax = (p1[0] - p0[0], p1[1] - p0[1], p1[2] - p0[2])
    length = math.sqrt(sum(c * c for c in ax))
    ax = _norm(ax)
    helper = (0.0, 1.0, 0.0) if abs(ax[1]) < 0.9 else (1.0, 0.0, 0.0)
    u = _norm((ax[1] * helper[2] - ax[2] * helper[1],
               ax[2] * helper[0] - ax[0] * helper[2],
               ax[0] * helper[1] - ax[1] * helper[0]))
    v = (ax[1] * u[2] - ax[2] * u[1],
         ax[2] * u[0] - ax[0] * u[2],
         ax[0] * u[1] - ax[1] * u[0])
    verts, norms, uvs, faces = [], [], [], []
    for i in range(seg):
        a = 2 * math.pi * i / seg
        d = (u[0] * math.cos(a) + v[0] * math.sin(a),
             u[1] * math.cos(a) + v[1] * math.sin(a),
             u[2] * math.cos(a) + v[2] * math.sin(a))
        verts.append((p0[0] + r * d[0], p0[1] + r * d[1], p0[2] + r * d[2]))
        norms.append(d)
        uvs.append((i / seg, 0.0))
    for i in range(seg):
        a = 2 * math.pi * i / seg
        d = (u[0] * math.cos(a) + v[0] * math.sin(a),
             u[1] * math.cos(a) + v[1] * math.sin(a),
             u[2] * math.cos(a) + v[2] * math.sin(a))
        verts.append((p1[0] + r * d[0], p1[1] + r * d[1], p1[2] + r * d[2]))
        norms.append(d)
        uvs.append((i / seg, 1.0))
    for i in range(seg):
        j = (i + 1) % seg
        faces.append((i, j, seg + j, seg + i))
    if caps:
        for end, idx in ((p0, 0), (p1, 1)):
            nb = _norm(ax if idx == 1 else (-ax[0], -ax[1], -ax[2]))
            center = len(verts)
            verts.append(end)
            norms.append(nb)
            uvs.append((0.5, 0.5))
            ring = range(seg) if idx == 0 else range(seg, 2 * seg)
            ring = list(ring)
            for k in range(seg):
                i1 = ring[k]
                i2 = ring[(k + 1) % seg]
                if idx == 0:
                    faces.append((center, i2, i1))
                else:
                    faces.append((center, i1, i2))
    return Prim(verts, norms, uvs, faces)


def torus(center, R, r, th0, th1, seg=40, tube_seg=10):
    """绕 X 轴的圆环（可取弧段）。theta=0 指向 +Y，+90° 指向 +Z（车后）。"""
    cx, cy, cz = center
    verts, norms, uvs, faces = [], [], [], []
    span = (th1 - th0)
    for i in range(seg + 1):
        th = th0 + span * i / seg
        rd = (0.0, math.cos(th), math.sin(th))
        cl = (cx, cy + R * rd[1], cz + R * rd[2])
        for j in range(tube_seg):
            ph = 2 * math.pi * j / tube_seg
            n = (math.sin(ph), rd[1] * math.cos(ph), rd[2] * math.cos(ph))
            verts.append((cl[0] + r * n[0], cl[1] + r * n[1], cl[2] + r * n[2]))
            norms.append(_norm(n))
            uvs.append((i / seg, j / tube_seg))
    for i in range(seg):
        for j in range(tube_seg):
            j2 = (j + 1) % tube_seg
            a = i * tube_seg + j
            b = i * tube_seg + j2
            c = (i + 1) * tube_seg + j2
            d = (i + 1) * tube_seg + j
            faces.append((a, b, c, d))
    return Prim(verts, norms, uvs, faces)


# ---------------------------------------------------------------------------
# 部件装配
# ---------------------------------------------------------------------------
def build_parts():
    parts = {}

    def add(part_name, material, prims):
        parts[part_name] = {"material": material, "prims": prims}

    # --- 车身：电池仓 + 座桶 + 前面板 + 脚踏板 + 挡泥板 ---
    body = []
    body.append(box(0.0, 0.400, 0.100, 0.190, 0.220, 0.440, taper=0.88))   # 电池仓
    body.append(box(0.0, 0.610, 0.420, 0.200, 0.200, 0.300, taper=0.80))   # 座桶
    body.append(box(0.0, 0.740, -0.430, 0.170, 0.260, 0.220, taper=0.78))  # 前面板
    body.append(box(0.125, 0.300, 0.090, 0.060, 0.030, 0.340))            # 右脚踏板
    body.append(box(-0.125, 0.300, 0.090, 0.060, 0.030, 0.340))           # 左脚踏板
    body.append(box(0.0, 0.590, 0.560, 0.150, 0.120, 0.160, taper=0.85))  # 尾灯座
    add("EB_Body", MAT_BODY, body)

    # --- 车架金属件：头管 / 把立 / 车把 / 前叉 / 座管 / 挡泥板支撑 / 曲柄 ---
    frame = []
    frame.append(cylinder((0.0, 0.620, -0.500), (0.0, 0.860, -0.545), 0.032, 18))   # 头管
    frame.append(cylinder((0.0, 0.980, -0.578), (0.0, 0.620, 0.470), 0.022, 14))    # 座管斜梁
    frame.append(cylinder((0.0, 0.600, 0.470), (0.0, 0.760, 0.455), 0.024, 14))    # 座管
    frame.append(cylinder((0.0, 0.240, FRONT_Z), (0.0, 0.240, REAR_Z), 0.026, 14))  # 下管
    add("EB_Frame", MAT_FRAME, frame)

    # --- 转向件：把立 / 车把 / 前叉（随转向骨转动） ---
    steer = []
    steer.append(cylinder((0.0, 0.855, -0.545), (0.0, 0.980, -0.578), 0.022, 14))   # 把立
    for sx in (-1.0, 1.0):                                                        # 前叉
        steer.append(cylinder((sx * 0.085, 0.640, -0.520), (sx * 0.085, 0.240, -0.600), 0.016, 12))
    steer.append(box(0.0, 0.640, -0.520, 0.200, 0.030, 0.050))                     # 前叉肩
    steer.append(cylinder((-0.285, 0.980, -0.578), (0.285, 0.980, -0.578), 0.014, 16))
    steer.append(cylinder((-0.285, 0.980, -0.578), (-0.165, 0.980, -0.578), 0.019, 14))  # 左握把
    steer.append(cylinder((0.165, 0.980, -0.578), (0.285, 0.980, -0.578), 0.019, 14))   # 右握把
    steer.append(box(0.0, 1.020, -0.560, 0.120, 0.030, 0.070, taper=0.8))              # 仪表
    steer.append(cylinder((-0.090, 1.010, -0.560), (-0.130, 1.120, -0.520), 0.008, 10))  # 左后视镜杆
    steer.append(cylinder((0.090, 1.010, -0.560), (0.130, 1.120, -0.520), 0.008, 10))   # 右后视镜杆
    steer.append(box(-0.135, 1.135, -0.520, 0.020, 0.055, 0.090, taper=0.9))           # 左镜
    steer.append(box(0.135, 1.135, -0.520, 0.020, 0.055, 0.090, taper=0.9))            # 右镜
    add("EB_Steer", MAT_FRAME, steer)

    # --- 坐垫 ---
    add("EB_Seat", MAT_SEAT, [box(0.0, 0.800, 0.440, 0.300, 0.070, 0.340, taper=0.85)])

    # --- 车轮 ---
    for tag, z in (("F", FRONT_Z), ("R", REAR_Z)):
        tire = [torus((0.0, AXLE_Y, z), WHEEL_R - TIRE_TUBE_R, TIRE_TUBE_R, 0.0, 2 * math.pi, 44, 10)]
        add("EB_Tire_%s" % tag, MAT_TIRE, tire)
        rim = [torus((0.0, AXLE_Y, z), RIM_R, 0.011, 0.0, 2 * math.pi, 40, 8),
               cylinder((-HUB_HALF_LEN, AXLE_Y, z), (HUB_HALF_LEN, AXLE_Y, z), HUB_R, 18)]
        for k in range(8):
            a = 2 * math.pi * k / 8
            p0 = (0.0, AXLE_Y + HUB_R * math.cos(a), z + HUB_R * math.sin(a))
            p1 = (0.0, AXLE_Y + (RIM_R - 0.012) * math.cos(a), z + (RIM_R - 0.012) * math.sin(a))
            rim.append(cylinder(p0, p1, 0.0045, 6))
        add("EB_Rim_%s" % tag, MAT_RIM, rim)

    # --- 灯 ---
    add("EB_Light_Front", MAT_LIGHT_F,
        [box(0.0, 0.905, -0.585, 0.120, 0.085, 0.070, taper=0.75)])
    add("EB_Light_Rear", MAT_LIGHT_R,
        [box(0.0, 0.630, 0.640, 0.090, 0.045, 0.030)])

    # --- 曲柄与脚踏 ---
    pedal = [box(0.105, 0.215, 0.430, 0.022, 0.160, 0.045),      # 右曲柄
             box(-0.105, 0.215, 0.430, 0.022, 0.160, 0.045),     # 左曲柄
             box(0.185, 0.150, 0.430, 0.090, 0.022, 0.075),      # 右脚踏
             box(-0.185, 0.150, 0.430, 0.090, 0.022, 0.075),     # 左脚踏
             cylinder((-0.100, 0.215, 0.430), (0.100, 0.215, 0.430), 0.028, 14)]  # 中轴
    add("EB_Pedal", MAT_PEDAL, pedal)

    # --- 挡泥板（车色）---
    fender = [
        torus((0.0, AXLE_Y, REAR_Z), 0.262, 0.016, math.radians(-18), math.radians(105), 30, 8),
        torus((0.0, AXLE_Y, FRONT_Z), 0.262, 0.016, math.radians(-72), math.radians(22), 30, 8),
    ]
    add("EB_Fender", MAT_BODY, fender)

    return parts


# ---------------------------------------------------------------------------
# OBJ 输出（每个部件一个文件，材质靠 part→material 映射）
# ---------------------------------------------------------------------------
def write_obj(path, part):
    """写单个 OBJ；UV 按图元分配到 4x4 网格中的独立格子，避免重叠。"""
    prims = part["prims"]
    grid = 4
    cell_w = 1.0 / grid
    verts, norms, uvs, faces = [], [], [], []
    for pi, pr in enumerate(prims):
        gx = pi % grid
        gy = pi // grid
        base = len(verts)
        for v in pr.verts:
            verts.append(v)
        for n in pr.norms:
            norms.append(n)
        for (uu, vv) in pr.uvs:
            uvs.append((gx * cell_w + uu * cell_w, gy * cell_w + vv * cell_w))
        for f in pr.faces:
            faces.append(tuple(i + base for i in f))
    # 绕序自检：几何法线必须与顶点法线同向，否则翻转该面（防止背面剔除吃掉几何）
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
        f.write("# 深圳电鸡模拟器 · 主角电鸡 · 程序化生成（自制，CC0 级别自有许可）\n")
        f.write("# 生成器: game/Tools/Ebike/generate_ebike.py\n")
        f.write("# 单位: 米；原点在底部中心；朝向 -Z 为前\n")
        f.write("o %s\n" % path.rsplit("/", 1)[-1].rsplit(".", 1)[0])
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
        "bbox_min": [round(min(xs), 4), round(min(ys), 4), round(min(zs), 4)],
        "bbox_max": [round(max(xs), 4), round(max(ys), 4), round(max(zs), 4)],
    }


def main():
    here = os.path.dirname(os.path.abspath(__file__))
    project = os.path.dirname(os.path.dirname(here))          # game/
    out_dir = os.path.join(project, "Assets", "Models", "Ebike")
    os.makedirs(out_dir, exist_ok=True)
    parts = build_parts()
    manifest = {
        "asset": "EB_主角电鸡",
        "kind": "vehicle_scooter",
        "source": "自制程序化几何（本项目自有代码）",
        "license": "本仓库自有授权，可商用；无第三方素材、无 AI 生成素材、无附加限制",
        "generator": "game/Tools/Ebike/generate_ebike.py",
        "units": "meter",
        "forward": "-Z",
        "origin": "底部中心（y=0）",
        "materials": MATERIALS,
        "parts": {},
    }
    total_tris = 0
    for name, part in parts.items():
        stats = write_obj(os.path.join(out_dir, name + ".obj"), part)
        manifest["parts"][name] = {"material": part["material"], **stats}
        total_tris += stats["triangles"]
    manifest["total_triangles"] = total_tris
    manifest["total_faces"] = sum(v["faces"] for v in manifest["parts"].values())
    with open(os.path.join(out_dir, "manifest.json"), "w", encoding="utf-8", newline="\n") as f:
        json.dump(manifest, f, ensure_ascii=False, indent=2)
    with open(os.path.join(here, "manifest.json"), "w", encoding="utf-8", newline="\n") as f:
        json.dump(manifest, f, ensure_ascii=False, indent=2)
    print("parts=%d total_triangles=%d out=%s" % (len(parts), total_tris, out_dir))


if __name__ == "__main__":
    main()
