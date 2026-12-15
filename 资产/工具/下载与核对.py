#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""M1 CC0 材质与 HDRI 下载器。

只从 Poly Haven 与 ambientCG 两个 CC0 站点下载；逐项记录来源 URL、作者、许可、
分辨率、贴图通道、体积与 SHA-256。抓取资产页许可文本作为可核对证据。

用法：python 下载与核对.py [--root <资产目录>]
"""
import argparse
import datetime
import hashlib
import io
import json
import os
import re
import shutil
import urllib.request
import urllib.parse
import zipfile

PROXY = "http://127.0.0.1:7890"  # 见 MEMORY.md：本机系统代理 Clash Verge
UA = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0.0.0 Safari/537.36"
OPENER = urllib.request.build_opener(urllib.request.ProxyHandler({"http": PROXY, "https": PROXY}))

PH_API = "https://api.polyhaven.com"
PH_DL = "https://dl.polyhaven.org/file/ph-assets"

# M1 材质需求 → 具体资产。res=1K：需求文档 9.5「单张 ≤1024」。
PH_TEXTURES = [
    # (polyhaven slug, M1 用途, 直接使用/派生说明)
    ("asphalt_02", "沥青路面（机动车道与一般路面）", "直接使用；湿滑变体在引擎侧由本材质派生"),
    ("painted_concrete", "非机动车道涂层基材（绿/红涂层，引擎侧染色）", "引擎侧调色后使用"),
    ("concrete_layers_02", "混凝土（人行道、花箱、建筑基座）", "直接使用"),
    ("concrete_pavement", "混凝土（路口、路缘、跨线桥体块）", "直接使用"),
    ("brick_wall_006", "砖墙（城中村握手楼、旧楼外墙）", "直接使用"),
    ("floor_tiles_08", "瓷砖/地砖（底商与骑楼地面）", "直接使用"),
    ("metal_plate", "金属（护栏、充电桩、空调外机、垃圾桶）", "直接使用"),
    ("rusty_metal_02", "金属旧化（配电箱、垃圾棚、旧护栏）", "直接使用"),
    ("painted_metal_shutter", "店招面板底材（卷帘门、店招背板）", "底材直接使用；霓虹发光层自制"),
]

# ambientCG 资产（1K-JPG 包）。maps: 需要保留的贴图名；q: 站点搜索关键词
CG_ASSETS = [
    ("Facade021A", "玻璃幕墙（写字楼立面）", ["Color", "NormalGL", "Roughness", "AmbientOcclusion", "Emission"], "glass facade"),
    ("Plastic018B", "塑料件（外卖箱、车壳、坐垫壳体）", ["Color", "NormalGL", "Roughness"], "plastic"),
]

PH_HDRIS = [
    ("sunset_jhbcentral", "黄昏城市天光（17:30 时段预设）"),
    ("modern_evening_street", "蓝调/傍晚街景天光（18:30 时段预设）"),
    ("shanghai_bund", "夜景天光（19:30+ 时段预设，中国城市霓虹）"),
    ("kloofendal_48d_partly_cloudy_puresky", "晴天补光（环境反射与日光底子）"),
]

PH_MAP_KEYS = [("Diffuse", "diff", "albedo/基色"), ("nor_gl", "nor", "法线"),
               ("Rough", "rough", "粗糙度"), ("AO", "ao", "环境光遮蔽")]


def http_get(url, timeout=180):
    req = urllib.request.Request(url, headers={"User-Agent": UA, "Accept": "*/*"})
    with OPENER.open(req, timeout=timeout) as r:
        return r.read()


def http_get_json(url):
    return json.loads(http_get(url).decode("utf-8"))


def sha256_bytes(b):
    return hashlib.sha256(b).hexdigest()


def license_snippets(url, patterns=("CC0", "public domain", "Public Domain", "Creative Commons")):
    """抓资产页上的许可相关文字，作为逐项可核对的证据片段。"""
    try:
        html = http_get(url).decode("utf-8", "replace")
    except Exception as e:
        return [f"[抓取失败] {e}"]
    out, seen = [], set()
    for pat in patterns:
        for m in re.finditer(re.escape(pat), html):
            frag = re.sub(r"<[^>]+>", " ", html[max(0, m.start() - 160): m.end() + 160])
            frag = re.sub(r"\s+", " ", frag).strip()
            if frag not in seen and len(frag) > 20:
                seen.add(frag)
                out.append(frag)
            if len(out) >= 3:
                return out
    return out or ["[页面未匹配到许可关键词]"]


def save(path, data):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "wb") as f:
        f.write(data)
    return len(data)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--root", default=os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
    args = ap.parse_args()
    root = os.path.abspath(args.root)
    mat_root = os.path.join(root, "材质")
    hdri_root = os.path.join(root, "HDRI")
    ev_root = os.path.join(root, "来源证据")
    for d in (mat_root, hdri_root, ev_root):
        os.makedirs(d, exist_ok=True)

    today = datetime.date.today().isoformat()
    records = []

    # ---------- Poly Haven 材质 ----------
    for slug, usage, usage_note in PH_TEXTURES:
        files = http_get_json(f"{PH_API}/files/{slug}")
        info = http_get_json(f"{PH_API}/info/{slug}")
        page = f"https://polyhaven.com/a/{slug}"
        out_dir = os.path.join(mat_root, slug)
        maps = []
        for key, short, cn in PH_MAP_KEYS:
            if key not in files or "1k" not in files[key]:
                continue
            variants = files[key]["1k"]
            fmt = "jpg" if "jpg" in variants else next(iter(variants))
            meta = variants[fmt]
            url = meta["url"]
            data = http_get(url)
            fname = f"{slug}_{short}_1k.{fmt}"
            size = save(os.path.join(out_dir, fname), data)
            maps.append({"通道": cn, "文件": f"材质/{slug}/{fname}", "格式": fmt.upper(),
                         "分辨率": "1024x1024", "字节": size,
                         "sha256": sha256_bytes(data),
                         "md5_来源站点提供": meta.get("md5", ""),
                         "md5_本地校验": hashlib.md5(data).hexdigest(),
                         "下载URL": url})
        ev = license_snippets(page)
        with open(os.path.join(ev_root, f"{slug}.license.txt"), "w", encoding="utf-8") as f:
            f.write(f"来源页面: {page}\n抓取日期: {today}\n\n")
            f.write("\n---\n".join(ev))
        records.append({
            "资产名": info.get("name"), "slug": slug, "类型": "材质",
            "M1 用途": usage, "用途说明": usage_note,
            "来源站点": "Poly Haven", "来源页面": page,
            "作者": "; ".join(f"{k} ({v})" for k, v in (info.get("authors") or {}).items()),
            "许可": "CC0 1.0 (Public Domain Dedication)",
            "许可证据": f"来源证据/{slug}.license.txt",
            "许可证据片段": ev[0] if ev else "",
            "源站最大分辨率": "x".join(str(x) for x in (info.get("max_resolution") or [])),
            "入库分辨率": "1024x1024 (1K)",
            "贴图通道": [m["通道"] for m in maps],
            "文件": [m["文件"] for m in maps],
            "总字节": sum(m["字节"] for m in maps),
            "sha256": {m["文件"]: m["sha256"] for m in maps},
            "下载日期": today,
            "详细": maps,
        })
        print(f"[ok] PH 材质 {slug}: {len(maps)} 张")

    # ---------- ambientCG 材质 ----------
    for asset_id, usage, keep_maps, query in CG_ASSETS:
        page = f"https://ambientcg.com/a/{asset_id}"
        # 站点 API 的 assetId 参数不生效，改用关键词搜索后按 assetId 精确匹配
        search = http_get_json(
            f"https://ambientcg.com/api/v2/full_json?type=Material&q={urllib.parse.quote(query)}&limit=60")
        a = next((x for x in search.get("foundAssets", []) if x["assetId"] == asset_id), None)
        if a is None:
            raise RuntimeError(f"ambientCG 未在关键词 {query!r} 的结果中命中 {asset_id}")
        zip_url = f"https://ambientcg.com/get?file={asset_id}_1K-JPG.zip"
        blob = http_get(zip_url)
        out_dir = os.path.join(mat_root, asset_id)
        os.makedirs(out_dir, exist_ok=True)
        zf = zipfile.ZipFile(io.BytesIO(blob))
        maps = []
        for name in zf.namelist():
            base = os.path.basename(name)
            if not base.lower().endswith((".jpg", ".png")):
                continue
            stem = os.path.splitext(base)[0]  # 例 Facade021A_1K_NormalGL
            parts = stem.split("_")
            mapname = parts[-1] if len(parts) >= 3 else ""
            if mapname not in keep_maps:
                continue
            data = zf.read(name)
            fname = f"{asset_id}_1K_{mapname}{os.path.splitext(base)[1].lower()}"
            size = save(os.path.join(out_dir, fname), data)
            maps.append({"通道": mapname, "文件": f"材质/{asset_id}/{fname}",
                         "格式": os.path.splitext(base)[1].upper().lstrip("."),
                         "分辨率": "1024x1024", "字节": size,
                         "sha256": sha256_bytes(data), "md5_本地校验": hashlib.md5(data).hexdigest(),
                         "下载URL": zip_url})
        ev = license_snippets(page)
        with open(os.path.join(ev_root, f"{asset_id}.license.txt"), "w", encoding="utf-8") as f:
            f.write(f"来源页面: {page}\n下载包: {zip_url}\n抓取日期: {today}\n\n")
            f.write("\n---\n".join(ev))
        records.append({
            "资产名": a.get("displayName"), "slug": asset_id, "类型": "材质",
            "M1 用途": usage, "用途说明": "直接使用",
            "来源站点": "ambientCG", "来源页面": page,
            "作者": "ambientCG 社区贡献者（站点 API 不返回作者字段，资产页 {0} 亦未公开标注作者）".format(page),
            "许可": "CC0 1.0 (Public Domain Dedication)",
            "许可证据": f"来源证据/{asset_id}.license.txt",
            "许可证据片段": ev[0] if ev else "",
            "源站最大分辨率": "1024x1024 (1K 包)",
            "入库分辨率": "1024x1024 (1K)",
            "站点标签": ", ".join(a.get("tags") or []),
            "发布日期": a.get("releaseDate"),
            "贴图通道": [m["通道"] for m in maps],
            "文件": [m["文件"] for m in maps],
            "总字节": sum(m["字节"] for m in maps),
            "sha256": {m["文件"]: m["sha256"] for m in maps},
            "下载日期": today,
            "详细": maps,
        })
        print(f"[ok] CG 材质 {asset_id}: {len(maps)} 张")

    # ---------- Poly Haven HDRI ----------
    for slug, usage in PH_HDRIS:
        files = http_get_json(f"{PH_API}/files/{slug}")
        info = http_get_json(f"{PH_API}/info/{slug}")
        page = f"https://polyhaven.com/a/{slug}"
        variants = files["hdri"]["1k"]
        fmt = "hdr" if "hdr" in variants else next(iter(variants))
        url = variants[fmt]["url"]
        data = http_get(url)
        out_dir = os.path.join(hdri_root, slug)
        fname = f"{slug}_1k.{fmt}"
        size = save(os.path.join(out_dir, fname), data)
        ev = license_snippets(page)
        with open(os.path.join(ev_root, f"{slug}.license.txt"), "w", encoding="utf-8") as f:
            f.write(f"来源页面: {page}\n抓取日期: {today}\n\n")
            f.write("\n---\n".join(ev))
        records.append({
            "资产名": info.get("name"), "slug": slug, "类型": "HDRI",
            "M1 用途": usage, "用途说明": "直接使用（引擎侧转成环境光/反射探针）",
            "来源站点": "Poly Haven", "来源页面": page,
            "作者": "; ".join(f"{k} ({v})" for k, v in (info.get("authors") or {}).items()),
            "许可": "CC0 1.0 (Public Domain Dedication)",
            "许可证据": f"来源证据/{slug}.license.txt",
            "许可证据片段": ev[0] if ev else "",
            "源站最大分辨率": "x".join(str(x) for x in (info.get("max_resolution") or [])),
            "入库分辨率": "1024x512 (1K equirect)",
            "贴图通道": ["RGBE .hdr 全景"],
            "文件": [f"HDRI/{slug}/{fname}"],
            "总字节": size,
            "sha256": {f"HDRI/{slug}/{fname}": sha256_bytes(data)},
            "下载日期": today,
            "详细": [{"通道": "HDR", "文件": f"HDRI/{slug}/{fname}", "格式": fmt.upper(),
                      "分辨率": "1024x512", "字节": size, "sha256": sha256_bytes(data),
                      "md5_本地校验": hashlib.md5(data).hexdigest(), "下载URL": url}],
        })
        print(f"[ok] PH HDRI {slug}: {size} B")

    out_json = os.path.join(root, "资产清单.json")
    with open(out_json, "w", encoding="utf-8", newline="\n") as f:
        json.dump({"生成日期": today, "记录数": len(records), "资产": records}, f, ensure_ascii=False, indent=2)
    print(f"\n写出 {out_json}：{len(records)} 条，总体积 {sum(r['总字节'] for r in records) / 1048576:.1f} MB")


if __name__ == "__main__":
    main()
