"""M1 程序化几何自检：直接回读 .glb / .png / metadata.json，核对尺度与一致性。

    python 资产/程序化/tools/check.py

退出码 0 = 全部通过；非 0 = 有失败项。
不依赖 generate.py 的内存状态，因此能真正验证产物文件本身。
"""

import json
import os
import struct
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))


def parse_glb(path):
    with open(path, "rb") as f:
        raw = f.read()
    magic, version, total = struct.unpack("<III", raw[:12])
    assert magic == 0x46546C67, "%s 不是 glb" % path
    assert version == 2, "%s 版本不是 2.0" % path
    assert total == len(raw), "%s 长度字段不符" % path
    jlen, jtype = struct.unpack("<II", raw[12:20])
    assert jtype == 0x4E4F534A, "%s JSON chunk 错" % path
    gltf = json.loads(raw[20:20 + jlen].decode("utf-8"))
    blen, btype = struct.unpack("<II", raw[20 + jlen:28 + jlen])
    assert btype == 0x004E4942, "%s BIN chunk 错" % path
    bin_data = raw[28 + jlen:28 + jlen + blen]
    assert len(bin_data) == blen, "%s BIN 长度不符" % path
    return gltf, bin_data, len(raw)


def glb_triangles(gltf, bin_data):
    acc = gltf["accessors"]
    tris = 0
    for prim in gltf["meshes"][0]["primitives"]:
        tris += acc[prim["indices"]]["count"] // 3
    return tris


def glb_bbox(gltf):
    acc = gltf["accessors"]
    lo = [1e30] * 3
    hi = [-1e30] * 3
    for prim in gltf["meshes"][0]["primitives"]:
        a = acc[prim["attributes"]["POSITION"]]
        for i in range(3):
            lo[i] = min(lo[i], a["min"][i])
            hi[i] = max(hi[i], a["max"][i])
    return lo, hi


def png_size(path):
    with open(path, "rb") as f:
        head = f.read(24)
    assert head[:8] == b"\x89PNG\r\n\x1a\n", "%s 不是 PNG" % path
    w, h = struct.unpack(">II", head[16:24])
    return w, h


def main():
    meta_path = os.path.join(ROOT, "metadata.json")
    with open(meta_path, "r", encoding="utf-8") as f:
        meta = json.load(f)

    fails = []
    checked = 0
    for entry in meta["models"]:
        model_path = os.path.join(ROOT, entry["model"])
        preview_path = os.path.join(ROOT, entry["preview"])
        if not os.path.exists(model_path):
            fails.append("%s: 模型文件缺失" % entry["name"])
            continue
        if not os.path.exists(preview_path):
            fails.append("%s: 预览图缺失" % entry["name"])
            continue
        gltf, bin_data, nbytes = parse_glb(model_path)
        tris = glb_triangles(gltf, bin_data)
        if tris != entry["triangles"]:
            fails.append("%s: 三角面 %d ≠ 清单 %d" % (entry["name"], tris, entry["triangles"]))
        lo, hi = glb_bbox(gltf)
        for i in range(3):
            if abs(lo[i] - entry["bbox_min"][i]) > 1e-3 or abs(hi[i] - entry["bbox_max"][i]) > 1e-3:
                fails.append("%s: 包围盒与清单不符" % entry["name"])
                break
        w, h = png_size(preview_path)
        if w < 100 or h < 100:
            fails.append("%s: 预览图尺寸异常" % entry["name"])
        if len(gltf.get("materials", [])) == 0:
            fails.append("%s: 无材质槽" % entry["name"])
        checked += 1

    # 需求口径硬核对：非机动车道净宽 1.8–2.0 m
    bike = next(e for e in meta["models"] if e["name"] == "road_bike_lane")
    if not (1.8 <= bike["dimensions"]["clear_width_m"] <= 2.0):
        fails.append("非机动车道净宽 %.3f m 越出 1.8–2.0" % bike["dimensions"]["clear_width_m"])
    # S3 段位总和 800 m
    layout = meta["s3_segment_layout_m"]
    if abs(layout["total"] - 800.0) > 1e-6:
        fails.append("S3 段位总和 %.1f m ≠ 800 m" % layout["total"])

    print("回读核对 %d 个模型；失败 %d 项" % (checked, len(fails)))
    for f in fails:
        print("  FAIL:", f)
    return 1 if fails else 0


if __name__ == "__main__":
    sys.exit(main())
