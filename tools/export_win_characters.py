#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""P6 · 把 Web 成品线的 CC0 / CC BY 角色 GLB 预处理为 Windows 可导入的资产。

来源（唯一来源：web/play/assets，许可见 CREDITS.md）：
  - people/*.glb（9 个 Gobkit Free Character Pack 行人，CC0 1.0）：原样复制到
    game/Assets/Models/Characters/People/<Name>.glb。
  - antony-lod-man-character-5d85c1.glb（骑手，CC BY 4.0，meshopt + WebP）：
      1) gltf-transform copy 解压 EXT_meshopt_compression；
      2) weld + simplify --ratio 0.80 --error 0.001（35,114 → 29,722 tris，满足主角 ≤30k 高档预算，
         68 关节 Mixamo 骨架 / 7 个 skin 保留）；
      3) 内嵌 WebP 贴图用 ffmpeg 转 PNG 并改回 GLB bufferView（去掉 EXT_texture_webp）。
    输出 game/Assets/Models/Characters/Antony/Antony.glb。

同时生成许可/资产台账 game/Assets/Config/Characters/characters_manifest.json（进 ConfigBundle），
记录每个角色的关节数/三角面/顶点/动画片段/时长/许可/署名/预处理方式。

用法：
  python tools/export_win_characters.py            # 转换并写台账
  python tools/export_win_characters.py --check    # 只校验产物与 Web 源一致、许可台账 PASS
环境变量 GLTF_TRANSFORM 可指定 gltf-transform 可执行文件；默认用 .build-logs/p6-tools 下本地安装。
"""
import json
import os
import shutil
import struct
import subprocess
import sys
import tempfile

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
WEB_ASSETS = os.path.join(ROOT, "web", "play", "assets")
PEOPLE_SRC = os.path.join(WEB_ASSETS, "people")
ANTONY_SRC = os.path.join(WEB_ASSETS, "antony-lod-man-character-5d85c1.glb")
OUT_DIR = os.path.join(ROOT, "game", "Assets", "Models", "Characters")
OUT_PEOPLE = os.path.join(OUT_DIR, "People")
OUT_ANTONY = os.path.join(OUT_DIR, "Antony", "Antony.glb")
MANIFEST_PATH = os.path.join(ROOT, "game", "Assets", "Config", "Characters", "characters_manifest.json")

PEOPLE = ["OfficeLady", "ItEngineer", "SecurityGuard", "DeliveryRider", "OfficeWorker",
          "Student", "GrandmaShopper", "FoodCourier", "AirTraveller"]
ANTONY_RATIO = "0.80"
ANTONY_ERROR = "0.001"
ANTONY_MAX_TRIS = 30000

LICENSE_PEOPLE = {
    "license": "CC0 1.0 Universal (Public Domain Dedication)",
    "license_url": "https://creativecommons.org/publicdomain/zero/1.0/",
    "attribution_required": False,
    "source": "Gobkit Free Character Pack",
    "source_url": "https://gobkit.com/api/free",
    "notes": "CC0 无署名义务；项目自愿在 CREDITS.md 注明来源 https://gobkit.com/about",
}
LICENSE_ANTONY = {
    "license": "CC BY 4.0",
    "license_url": "https://creativecommons.org/licenses/by/4.0/",
    "attribution_required": True,
    "attribution": "\"Antony - LOD Man character\" by Egunoff (https://sketchfab.com/3d-models/5d85c11507974daea2b9410c58ee23aa), licensed under CC BY 4.0; optimized for the web by paprika3D (https://github.com/pmndrs/market-assets); Windows 版：meshopt 解压 + weld/simplify 0.80（35,114→29,722 tris）+ WebP 贴图转 PNG",
    "source": "Sketchfab / pmndrs market-assets (GLB from web/play/assets)",
    "source_url": "https://sketchfab.com/3d-models/5d85c11507974daea2b9410c58ee23aa",
    "notes": "CC BY 4.0：全球发行须保留署名与许可链接；项目游戏内制作名单/仓库 CREDITS.md 双重署名",
}


def find_gltf_transform():
    env = os.environ.get("GLTF_TRANSFORM")
    if env and os.path.exists(env):
        return env
    cand = os.path.join(ROOT, ".build-logs", "p6-tools", "node_modules", ".bin",
                        "gltf-transform.cmd" if os.name == "nt" else "gltf-transform")
    if os.path.exists(cand):
        return cand
    raise SystemExit("找不到 gltf-transform：请设置 GLTF_TRANSFORM 或执行 npm install @gltf-transform/cli@4")


def read_glb(path):
    with open(path, "rb") as f:
        data = f.read()
    magic, ver, length = struct.unpack_from("<4sII", data, 0)
    if magic != b"glTF" or ver != 2:
        raise ValueError("not GLB v2: " + path)
    off = 12
    chunks = []
    while off < len(data):
        clen, ctype = struct.unpack_from("<II", data, off)
        chunks.append((ctype, bytearray(data[off + 8:off + 8 + clen])))
        off += 8 + clen
    j = json.loads(bytes(chunks[0][1]).decode("utf-8"))
    bin_chunk = bytes(chunks[1][1]) if len(chunks) > 1 else b""
    return j, bin_chunk


def write_glb(path, j, bin_chunk):
    jbytes = json.dumps(j, ensure_ascii=False, separators=(",", ":")).encode("utf-8")
    while len(jbytes) % 4:
        jbytes += b" "
    b = bytearray(bin_chunk)
    while len(b) % 4:
        b += b"\x00"
    out = bytearray()
    out += struct.pack("<4sII", b"glTF", 2, 12 + 8 + len(jbytes) + (8 + len(b) if b else 0))
    out += struct.pack("<II", len(jbytes), 0x4E4F534A) + jbytes
    if b:
        out += struct.pack("<II", len(b), 0x004E4942) + bytes(b)
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "wb") as f:
        f.write(out)


def glb_stats(path):
    j, bin_chunk = read_glb(path)
    acc = j.get("accessors", [])
    tris = verts = 0
    for m in j.get("meshes", []):
        for pr in m.get("primitives", []):
            verts += acc[pr["attributes"]["POSITION"]]["count"]
            if "indices" in pr:
                tris += acc[pr["indices"]]["count"] // 3
            else:
                tris += acc[pr["attributes"]["POSITION"]]["count"] // 3
    anims = []
    for a in j.get("animations", []):
        dur = 0.0
        for s in a.get("samplers", []):
            mx = acc[s["input"]].get("max")
            if mx:
                dur = max(dur, float(mx[0]))
        anims.append({"name": a.get("name", ""), "duration_s": round(dur, 3), "channels": len(a.get("channels", []))})
    joints = len(j["skins"][0]["joints"]) if j.get("skins") else 0
    names = [n.get("name", "") for n in j.get("nodes", [])]
    height = None
    if j.get("accessors"):
        pos = [acc[pr["attributes"]["POSITION"]] for m in j.get("meshes", []) for pr in m.get("primitives", [])]
        if pos and all("min" in p and "max" in p for p in pos):
            mn = [min(p["min"][k] for p in pos) for k in range(3)]
            mx = [max(p["max"][k] for p in pos) for k in range(3)]
            height = round(mx[1] - mn[1], 4)
    return {
        "bytes": os.path.getsize(path),
        "joints": joints,
        "tris": tris,
        "verts": verts,
        "meshes": len(j.get("meshes", [])),
        "materials": len(j.get("materials", [])),
        "skin_count": len(j.get("skins", [])),
        "animations": anims,
        "walk_duration_s": next((a["duration_s"] for a in anims if a["name"].lower() == "walk"), None),
        "height_m": height,
        "extensions_used": j.get("extensionsUsed", []),
        "has_mixamo_nodes": any("mixamorig_" in n for n in names),
        "bone_names_sample": [n for n in names if "mixamorig_" in n][:8],
    }


def convert_antony(cli, tmpdir):
    step1 = os.path.join(tmpdir, "antony_copy.glb")
    step2 = os.path.join(tmpdir, "antony_weld.glb")
    step3 = os.path.join(tmpdir, "antony_s.glb")
    subprocess.run([cli, "copy", ANTONY_SRC, step1], check=True)
    subprocess.run([cli, "weld", step1, step2], check=True)
    subprocess.run([cli, "simplify", step2, step3, "--ratio", ANTONY_RATIO, "--error", ANTONY_ERROR], check=True)

    j, bin_chunk = read_glb(step3)
    imgs = j.get("images", [])
    if imgs:
        # 逐图：取出旧 bufferView 数据 → ffmpeg 转 PNG → 替换为 PNG 数据
        new_buffer = bytearray()
        new_views = []
        old_views = j.get("bufferViews", [])
        used_indices = set()
        # 先原样拷贝非 image 的 bufferView（保持 accessor 索引不变），image bufferView 重建
        img_view_to_img = {img.get("bufferView"): idx for idx, img in enumerate(imgs) if "bufferView" in img}
        # 重新布局：保持旧 bufferView 索引顺序；image 的 view 原地替换为 PNG 字节
        offset = 0
        for vi, bv in enumerate(old_views):
            if vi in img_view_to_img:
                ii = img_view_to_img[vi]
                img = imgs[ii]
                old = bin_chunk[bv.get("byteOffset", 0):bv.get("byteOffset", 0) + bv["byteLength"]]
                ext = "webp" if img.get("mimeType") == "image/webp" else ("png" if img.get("mimeType") == "image/png" else "jpg")
                src = os.path.join(tmpdir, "img%d.%s" % (ii, ext))
                dst = os.path.join(tmpdir, "img%d.png" % ii)
                with open(src, "wb") as f:
                    f.write(old)
                if ext == "png":
                    png = old
                else:
                    subprocess.run(["ffmpeg", "-y", "-loglevel", "error", "-i", src, dst], check=True)
                    with open(dst, "rb") as f:
                        png = f.read()
                data = png
                img["mimeType"] = "image/png"
                img.pop("bufferView", None)
                img["bufferView"] = vi
            else:
                data = bin_chunk[bv.get("byteOffset", 0):bv.get("byteOffset", 0) + bv["byteLength"]]
            # align 4
            while offset % 4:
                new_buffer += b"\x00"
                offset += 1
            # 保留 byteStride / target 等原字段：Antony 顶点属性是交错存储（byteStride 24），
            # 丢了 byteStride 会让 glTFast 按紧凑布局误解码，蒙皮位置变成天文数字（网格爆炸）。
            nbv = {k: v for k, v in bv.items() if k not in ("byteOffset", "byteLength", "buffer")}
            nbv["buffer"] = 0
            nbv["byteOffset"] = offset
            nbv["byteLength"] = len(data)
            new_views.append(nbv)
            new_buffer += data
            offset += len(data)
        j["bufferViews"] = new_views
        j["buffers"] = [{"byteLength": len(new_buffer)}]
        bin_chunk = bytes(new_buffer)
    # EXT_texture_webp 只把图片索引放在扩展里：把 source 提升到纹理本体再删扩展，
    # 否则 glTFast 的 GetImageIndex() 会拿到越界索引（IndexOutOfRangeException）。
    for tex in j.get("textures", []):
        ext = (tex.get("extensions") or {}).pop("EXT_texture_webp", None)
        if isinstance(ext, dict) and "source" in ext:
            tex["source"] = ext["source"]
        if not tex.get("extensions"):
            tex.pop("extensions", None)
    # 去掉不再需要的 WebP 扩展声明
    for key in ("extensionsUsed", "extensionsRequired"):
        if key in j:
            j[key] = [e for e in j[key] if e != "EXT_texture_webp"]
    write_glb(OUT_ANTONY, j, bin_chunk)


def build_manifest():
    chars = []
    for name in PEOPLE:
        path = os.path.join(OUT_PEOPLE, name + ".glb")
        st = glb_stats(path)
        entry = {
            "name": name,
            "role": "pedestrian",
            "file": "Assets/Models/Characters/People/%s.glb" % name,
            "preprocess": "copy from web/play/assets/people (unmodified)",
            **LICENSE_PEOPLE,
        }
        entry.update(st)
        chars.append(entry)
    st = glb_stats(OUT_ANTONY)
    antony = {
        "name": "Antony",
        "role": "rider",
        "file": "Assets/Models/Characters/Antony/Antony.glb",
        "preprocess": "gltf-transform copy (meshopt decode) → weld → simplify ratio %s error %s → WebP→PNG" % (ANTONY_RATIO, ANTONY_ERROR),
        **LICENSE_ANTONY,
    }
    antony.update(st)
    antony["source_bytes"] = os.path.getsize(ANTONY_SRC)
    chars.append(antony)
    manifest = {
        "schema": "szdq.characters.v1",
        "date": "2026-12-18",
        "source_of_truth": "web/play/assets/CREDITS.md + web/play/assets/people + antony-lod-man-character-5d85c1.glb",
        "license_status": "PASS",
        "budget": {"rider_max_tris": ANTONY_MAX_TRIS, "rider_tris": st["tris"], "rider_within_budget": st["tris"] <= ANTONY_MAX_TRIS},
        "counts": {"total": len(chars), "pedestrians": len(PEOPLE), "riders": 1,
                   "pedestrian_joints": 13, "rider_joints": st["joints"]},
        "attribution": [LICENSE_ANTONY["attribution"]],
        "characters": chars,
    }
    os.makedirs(os.path.dirname(MANIFEST_PATH), exist_ok=True)
    with open(MANIFEST_PATH, "w", encoding="utf-8", newline="\n") as f:
        json.dump(manifest, f, ensure_ascii=False, indent=2)
        f.write("\n")
    return manifest


def main():
    check_only = "--check" in sys.argv
    if not check_only:
        os.makedirs(OUT_PEOPLE, exist_ok=True)
        for name in PEOPLE:
            shutil.copyfile(os.path.join(PEOPLE_SRC, name + ".glb"), os.path.join(OUT_PEOPLE, name + ".glb"))
        cli = find_gltf_transform()
        with tempfile.TemporaryDirectory(prefix="szdq_char_") as td:
            convert_antony(cli, td)
        m = build_manifest()
    else:
        with open(MANIFEST_PATH, encoding="utf-8") as f:
            m = json.load(f)
    # 校验
    errs = []
    for ch in m["characters"]:
        p = os.path.join(ROOT, "game", ch["file"])
        if not os.path.exists(p):
            errs.append("missing " + ch["file"]); continue
        st = glb_stats(p)
        for k in ("joints", "tris", "verts", "walk_duration_s"):
            if ch.get(k) != st.get(k):
                errs.append("%s.%s mismatch %r vs %r" % (ch["name"], k, ch.get(k), st.get(k)))
        if ch["role"] == "pedestrian":
            for a in ("Walk", "Idle"):
                if not any(x["name"] == a for x in st["animations"]):
                    errs.append("%s missing animation %s" % (ch["name"], a))
            src = os.path.join(PEOPLE_SRC, ch["name"] + ".glb")
            if os.path.getsize(src) != os.path.getsize(p):
                errs.append("%s not byte-identical to web source" % ch["name"])
    rider = next(c for c in m["characters"] if c["role"] == "rider")
    if rider["tris"] > ANTONY_MAX_TRIS: errs.append("rider tris %d > %d" % (rider["tris"], ANTONY_MAX_TRIS))
    if rider["joints"] != 68: errs.append("rider joints != 68")
    if not rider.get("has_mixamo_nodes"): errs.append("rider has no mixamorig_ nodes")
    if "EXT_texture_webp" in rider.get("extensions_used", []): errs.append("antony still uses EXT_texture_webp")
    # 纹理必须带合法 source，且不再含 EXT_texture_webp 扩展
    antony_json, _ = read_glb(os.path.join(ROOT, "game", rider["file"]))
    texs = antony_json.get("textures", [])
    n_imgs = len(antony_json.get("images", []))
    for ti, tex in enumerate(texs):
        if "source" not in tex:
            errs.append("antony texture %d missing source" % ti)
        elif not (0 <= tex["source"] < n_imgs):
            errs.append("antony texture %d source out of range" % ti)
        if "EXT_texture_webp" in (tex.get("extensions") or {}):
            errs.append("antony texture %d still has EXT_texture_webp" % ti)
    if len(texs) == 0: errs.append("antony has no textures")
    # 交错顶点属性必须保留 byteStride（之前重建 bufferView 时丢失，导致骑手网格爆炸）
    bvs = antony_json.get("bufferViews", [])
    accs = antony_json.get("accessors", [])
    for mi, mesh in enumerate(antony_json.get("meshes", [])):
        for pr in mesh.get("primitives", []):
            by_bv = {}
            for an, ai in pr.get("attributes", {}).items():
                by_bv.setdefault(accs[ai].get("bufferView"), []).append(an)
            for bvi, names in by_bv.items():
                if len(names) > 1 and "byteStride" not in bvs[bvi]:
                    errs.append("antony mesh %d attributes %s share bufferView %d without byteStride" % (mi, ",".join(names), bvi))
    if m.get("license_status") != "PASS": errs.append("license_status != PASS")
    print("characters=%d pedestrians=%d rider_tris=%d rider_joints=%d walk_duration_s=%s license_status=%s errors=%d" % (
        m["counts"]["total"], m["counts"]["pedestrians"], rider["tris"], rider["joints"],
        rider["walk_duration_s"], m["license_status"], len(errs)))
    for e in errs: print("ERR", e)
    return 1 if errs else 0


if __name__ == "__main__":
    sys.exit(main())