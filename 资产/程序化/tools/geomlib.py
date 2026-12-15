"""极简网格库（仅标准库）——M1 程序化场景几何。

坐标约定：1 单位 = 1 米；Y 轴向上；X 横向；Z 沿路段前进方向。
只做四件事：累积三角面、导出 glTF 2.0 (.glb)、算包围盒、正交预览图。
"""

import json
import math
import struct
import zlib

# ---------------------------------------------------------------- 向量


def sub(a, b):
    return (a[0] - b[0], a[1] - b[1], a[2] - b[2])


def add(a, b):
    return (a[0] + b[0], a[1] + b[1], a[2] + b[2])


def mul(a, s):
    return (a[0] * s, a[1] * s, a[2] * s)


def cross(a, b):
    return (a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0])


def dot(a, b):
    return a[0] * b[0] + a[1] * b[1] + a[2] * b[2]


def unit(a):
    n = math.sqrt(dot(a, a))
    return (a[0] / n, a[1] / n, a[2] / n) if n > 1e-12 else (0.0, 0.0, 0.0)


# ---------------------------------------------------------------- 网格


class Mesh:
    """面片集合。顶点按面复制（平面法线），便于简单可靠地写 glTF。"""

    def __init__(self, name):
        self.name = name
        self.positions = []  # [(x,y,z), ...]
        self.normals = []
        self.indices = []
        self.face_mats = []  # 每个三角面的材质槽

    # -- 基本面 ------------------------------------------------------
    def add_tri(self, a, b, c, mat, ref=None):
        n = cross(sub(b, a), sub(c, a))
        if dot(n, n) < 1e-16:
            return
        n = unit(n)
        if ref is not None:
            # ref 指向实体内部时，翻转绕序使法线朝外
            centroid = mul(add(add(a, b), c), 1.0 / 3.0)
            if dot(n, sub(centroid, ref)) < 0:
                b, c = c, b
                n = mul(n, -1.0)
        base = len(self.positions)
        for p in (a, b, c):
            self.positions.append(p)
            self.normals.append(n)
        self.indices.extend((base, base + 1, base + 2))
        self.face_mats.append(mat)

    def add_quad(self, a, b, c, d, mat, ref=None):
        self.add_tri(a, b, c, mat, ref)
        self.add_tri(a, c, d, mat, ref)

    # -- 常用体块 ----------------------------------------------------
    def add_box(self, x0, y0, z0, x1, y1, z1, mat):
        """轴对齐长方体。"""
        center = ((x0 + x1) / 2, (y0 + y1) / 2, (z0 + z1) / 2)
        v = {
            "000": (x0, y0, z0), "100": (x1, y0, z0), "110": (x1, y1, z0), "010": (x0, y1, z0),
            "001": (x0, y0, z1), "101": (x1, y0, z1), "111": (x1, y1, z1), "011": (x0, y1, z1),
        }
        for face in (("000", "100", "110", "010"), ("001", "011", "111", "101"),
                     ("000", "001", "101", "100"), ("010", "110", "111", "011"),
                     ("000", "010", "011", "001"), ("100", "101", "111", "110")):
            self.add_quad(*[v[k] for k in face], mat, ref=center)

    def add_cylinder(self, cx, cy, cz, radius, height, mat, seg=12, axis="y", ref=None):
        """圆柱/圆台（等径）。axis: 'x' | 'y' | 'z'，底面在 axis 坐标最小处。"""
        center = (cx, cy, cz)
        ring0, ring1 = [], []
        for i in range(seg):
            ang = 2 * math.pi * i / seg
            u, v = math.cos(ang) * radius, math.sin(ang) * radius
            if axis == "y":
                ring0.append((cx + u, cy, cz + v))
                ring1.append((cx + u, cy + height, cz + v))
            elif axis == "x":
                ring0.append((cx, cy + u, cz + v))
                ring1.append((cx + height, cy + u, cz + v))
            else:
                ring0.append((cx + u, cy + v, cz))
                ring1.append((cx + u, cy + v, cz + height))
        for i in range(seg):
            j = (i + 1) % seg
            self.add_quad(ring0[i], ring0[j], ring1[j], ring1[i], mat, ref=center)
        # 端盖（扇形）
        for i in range(1, seg - 1):
            self.add_tri(ring0[0], ring0[i + 1], ring0[i], mat, ref=center)
            self.add_tri(ring1[0], ring1[i], ring1[i + 1], mat, ref=center)

    def add_prism(self, profile, y0, y1, mat):
        """把 XZ 平面的多边形沿 Y 拉伸成柱体。profile: [(x,z), ...] 逆时针。"""
        cx = sum(p[0] for p in profile) / len(profile)
        cz = sum(p[1] for p in profile) / len(profile)
        ref = (cx, (y0 + y1) / 2, cz)
        top = [(x, y1, z) for x, z in profile]
        bot = [(x, y0, z) for x, z in profile]
        n = len(profile)
        for i in range(n):
            j = (i + 1) % n
            self.add_quad(bot[i], bot[j], top[j], top[i], mat, ref=ref)
        for i in range(1, n - 1):
            self.add_tri(bot[0], bot[i], bot[i + 1], mat, ref=ref)
            self.add_tri(top[0], top[i + 1], top[i], mat, ref=ref)

    # -- 统计 --------------------------------------------------------
    def bbox(self):
        if not self.positions:
            return ((0, 0, 0), (0, 0, 0))
        lo = [min(p[i] for p in self.positions) for i in range(3)]
        hi = [max(p[i] for p in self.positions) for i in range(3)]
        return (tuple(lo), tuple(hi))

    def triangles(self):
        return len(self.indices) // 3


# ---------------------------------------------------------------- glTF 导出


def write_glb(mesh, path, materials):
    """写出 glTF 2.0 二进制。materials: {名称: {"color": [r,g,b], "roughness": x, "metallic": x}}"""
    slots = sorted(materials.keys())
    slot_index = {name: i for i, name in enumerate(slots)}

    blob = bytearray()
    views = []  # (bufferView, byteLength)

    def push(data):
        while len(blob) % 4:
            blob.append(0)
        off = len(blob)
        blob.extend(data)
        views.append((len(views), off, len(data)))
        return len(views) - 1

    accessors = []
    mats = []
    primitives = []

    # 按材质槽分组
    groups = {}
    for t, mat in enumerate(mesh.face_mats):
        groups.setdefault(slot_index[mat], []).append(t)

    for slot, tris in groups.items():
        pos, nrm, idx = [], [], []
        for t in tris:
            for k in range(3):
                vi = mesh.indices[t * 3 + k]
                pos.append(mesh.positions[vi])
                nrm.append(mesh.normals[vi])
            idx.extend((len(idx), len(idx) + 1, len(idx) + 2))
        pos_data = b"".join(struct.pack("<3f", *p) for p in pos)
        nrm_data = b"".join(struct.pack("<3f", *n) for n in nrm)
        idx_data = b"".join(struct.pack("<I", i) for i in idx)
        v_pos = push(pos_data)
        v_nrm = push(nrm_data)
        v_idx = push(idx_data)
        lo = [min(p[i] for p in pos) for i in range(3)]
        hi = [max(p[i] for p in pos) for i in range(3)]
        a_pos = len(accessors)
        accessors.append({
            "bufferView": v_pos, "componentType": 5126, "count": len(pos), "type": "VEC3",
            "min": lo, "max": hi,
        })
        a_nrm = len(accessors)
        accessors.append({
            "bufferView": v_nrm, "componentType": 5126, "count": len(nrm), "type": "VEC3",
        })
        a_idx = len(accessors)
        accessors.append({
            "bufferView": v_idx, "componentType": 5125, "count": len(idx), "type": "SCALAR",
        })
        primitives.append({
            "attributes": {"POSITION": a_pos, "NORMAL": a_nrm},
            "indices": a_idx,
            "material": slot,
            "mode": 4,
        })

    for name in slots:
        m = materials[name]
        col = m.get("color", [0.8, 0.8, 0.8])
        mats.append({
            "name": name,
            "pbrMetallicRoughness": {
                "baseColorFactor": [col[0], col[1], col[2], 1.0],
                "roughness": m.get("roughness", 0.85),
                "metallic": m.get("metallic", 0.0),
            },
            "doubleSided": False,
        })

    gltf = {
        "asset": {"version": "2.0", "generator": "M1 procedural geometry generator"},
        "scene": 0,
        "scenes": [{"nodes": [0]}],
        "nodes": [{"mesh": 0, "name": mesh.name}],
        "meshes": [{"name": mesh.name, "primitives": primitives}],
        "materials": mats,
        "accessors": accessors,
        "bufferViews": [{"buffer": 0, "byteOffset": off, "byteLength": ln} for _, off, ln in views],
        "buffers": [{"byteLength": len(blob)}],
    }

    json_bytes = json.dumps(gltf, separators=(",", ":")).encode("utf-8")
    while len(json_bytes) % 4:
        json_bytes += b" "
    while len(blob) % 4:
        blob.append(0)

    total = 12 + 8 + len(json_bytes) + 8 + len(blob)
    with open(path, "wb") as f:
        f.write(struct.pack("<III", 0x46546C67, 2, total))
        f.write(struct.pack("<II", len(json_bytes), 0x4E4F534A))
        f.write(json_bytes)
        f.write(struct.pack("<II", len(blob), 0x004E4942))
        f.write(bytes(blob))
    return total


def read_glb_stats(path):
    """回读自检：解析 .glb 头与 JSON chunk，确认长度自洽。"""
    with open(path, "rb") as f:
        raw = f.read()
    magic, version, total = struct.unpack("<III", raw[:12])
    assert magic == 0x46546C67, "不是 glb 文件"
    assert version == 2, "glTF 版本不是 2.0"
    assert total == len(raw), "长度字段与文件大小不符"
    jlen, jtype = struct.unpack("<II", raw[12:20])
    assert jtype == 0x4E4F534A, "JSON chunk 类型错"
    gltf = json.loads(raw[20:20 + jlen].decode("utf-8"))
    return {
        "bytes": len(raw),
        "materials": len(gltf.get("materials", [])),
        "primitives": len(gltf["meshes"][0]["primitives"]),
    }


# ---------------------------------------------------------------- 正交预览


def _view_basis(mode):
    if mode == "top":
        d, up = (0.0, -1.0, 0.0), (0.0, 0.0, 1.0)
    elif mode == "front":
        d, up = (0.0, 0.0, -1.0), (0.0, 1.0, 0.0)
    elif mode == "side":
        d, up = (1.0, 0.0, 0.0), (0.0, 1.0, 0.0)
    else:  # iso
        d, up = unit((-1.0, -0.75, -1.0)), (0.0, 1.0, 0.0)
    right = unit(cross(up, d))
    true_up = cross(d, right)
    return d, right, true_up


def render_preview(mesh, path, materials, mode="iso", width=640, height=480, bg=(26, 28, 32)):
    """软件正交渲染（z-buffer + 朗伯着色）出 PNG。"""
    d, right, up = _view_basis(mode)
    lo, hi = mesh.bbox()
    center = tuple((lo[i] + hi[i]) / 2 for i in range(3))
    pts = []
    for p in mesh.positions:
        rel = sub(p, center)
        pts.append((dot(rel, right), dot(rel, up), dot(rel, d)))

    xs = [p[0] for p in pts] or [-1.0]
    ys = [p[1] for p in pts] or [-1.0]
    span_x = max(xs) - min(xs) or 1.0
    span_y = max(ys) - min(ys) or 1.0
    scale = min(width * 0.86 / span_x, height * 0.86 / span_y)
    ox = width / 2 - (min(xs) + max(xs)) / 2 * scale
    oy = height / 2 + (min(ys) + max(ys)) / 2 * scale

    zbuf = [1e30] * (width * height)
    color = [list(bg) for _ in range(width * height)]
    light = unit((0.35, 0.8, 0.45))

    slots = sorted(materials.keys())
    for t in range(len(mesh.indices) // 3):
        i0, i1, i2 = mesh.indices[t * 3:t * 3 + 3]
        p0, p1, p2 = pts[i0], pts[i1], pts[i2]
        sx = [(p[0] * scale + ox, height - (p[1] * scale + oy)) for p in (p0, p1, p2)]
        minx = max(0, int(math.floor(min(p[0] for p in sx))))
        maxx = min(width - 1, int(math.ceil(max(p[0] for p in sx))))
        miny = max(0, int(math.floor(min(p[1] for p in sx))))
        maxy = min(height - 1, int(math.ceil(max(p[1] for p in sx))))
        if minx > maxx or miny > maxy:
            continue
        area = (sx[1][0] - sx[0][0]) * (sx[2][1] - sx[0][1]) - (sx[2][0] - sx[0][0]) * (sx[1][1] - sx[0][1])
        if abs(area) < 1e-9:
            continue
        n = mesh.normals[i0]
        shade = 0.28 + 0.72 * max(0.0, dot(n, light))
        m = materials[mesh.face_mats[t]]
        base = m.get("color", [0.8, 0.8, 0.8])
        r = min(255, int(base[0] * 255 * shade))
        g = min(255, int(base[1] * 255 * shade))
        b = min(255, int(base[2] * 255 * shade))
        for py in range(miny, maxy + 1):
            for px in range(minx, maxx + 1):
                w0 = ((sx[1][0] - sx[0][0]) * (py + 0.5 - sx[0][1]) - (px + 0.5 - sx[0][0]) * (sx[1][1] - sx[0][1])) / area
                w1 = ((px + 0.5 - sx[0][0]) * (sx[2][1] - sx[0][1]) - (sx[2][0] - sx[0][0]) * (py + 0.5 - sx[0][1])) / area
                if w0 < 0 or w1 < 0 or w0 + w1 > 1:
                    continue
                w2 = 1.0 - w0 - w1
                depth = p0[2] * w2 + p1[2] * w1 + p2[2] * w0
                idx = py * width + px
                if depth < zbuf[idx]:
                    zbuf[idx] = depth
                    color[idx] = [r, g, b]

    raw = bytearray()
    for y in range(height):
        raw.append(0)
        row = color[y * width:(y + 1) * width]
        for px in row:
            raw.extend(px)

    def chunk(tag, data):
        c = struct.pack(">I", len(data)) + tag + data
        return c + struct.pack(">I", zlib.crc32(tag + data) & 0xFFFFFFFF)

    png = b"\x89PNG\r\n\x1a\n"
    png += chunk(b"IHDR", struct.pack(">IIBBBBB", width, height, 8, 2, 0, 0, 0))
    png += chunk(b"IDAT", zlib.compress(bytes(raw), 6))
    png += chunk(b"IEND", b"")
    with open(path, "wb") as f:
        f.write(png)
    return len(png)
