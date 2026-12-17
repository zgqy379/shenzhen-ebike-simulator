#!/usr/bin/env python3
"""抓取「车公庙地铁站-B口 → 白石洲地铁站-B口」真实骑行走廊数据。

数据源（均为公开接口，无需 Key）：
  - OSRM demo server /route/v1/cycling：路线几何、距离、分段路名
  - OpenStreetMap API 0.6 /map?bbox=：沿线建筑轮廓、道路、绿地、水系

只保留距路线走廊中心线 120 m 内的要素，做局部米制投影（+X 东、-Z 北、起点为原点）
与 Douglas-Peucker 简化后写入 web/play/data/city-route.json。脚本可重复运行，结果确定。
用法：python web/tools/fetch-city-route.py [--half-width 120]
"""
import argparse
import json
import math
import os
import sys
import time
import urllib.parse
import urllib.request
import xml.etree.ElementTree as ET
from datetime import datetime, timezone

OSRM = ("https://router.project-osrm.org/route/v1/cycling/"
        "114.027189,22.535947;113.966875,22.539656"
        "?overview=full&geometries=geojson&steps=true")
OSM_API = "https://api.openstreetmap.org/api/0.6/map?bbox={w},{s},{e},{n}"
UA = "szdq-web-route-builder/1.0 (shenzhen-ebike-simulator; offline game map data)"
OUT = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "play", "data", "city-route.json")


def get(url, timeout=90, retries=3):
    last = None
    for i in range(retries):
        try:
            req = urllib.request.Request(url, headers={"User-Agent": UA})
            with urllib.request.urlopen(req, timeout=timeout) as r:
                return r.read()
        except Exception as e:  # 429/5xx 退避重试
            last = e
            time.sleep(2.5 * (i + 1))
    raise last


def project(lat, lon, lat0, lon0):
    x = (lon - lon0) * 111320.0 * math.cos(math.radians(lat0))
    z = -(lat - lat0) * 110540.0
    return x, z


def seg_dist(px, pz, ax, az, bx, bz):
    dx, dz = bx - ax, bz - az
    l2 = dx * dx + dz * dz
    if l2 <= 1e-9:
        return math.hypot(px - ax, pz - az)
    t = max(0.0, min(1.0, ((px - ax) * dx + (pz - az) * dz) / l2))
    return math.hypot(px - (ax + t * dx), pz - (az + t * dz))


def poly_dist(pts, route):
    # 粗筛 + 精确：点到路线折线的最近距离
    best = 1e9
    for x, z in pts:
        for i in range(len(route) - 1):
            d = seg_dist(x, z, route[i][0], route[i][1], route[i + 1][0], route[i + 1][1])
            if d < best:
                best = d
                if best < 4:
                    return best
    return best


def rdp(pts, eps):
    if len(pts) <= 2:
        return pts
    ax, az = pts[0]
    bx, bz = pts[-1]
    idx, dmax = 0, 0.0
    for i in range(1, len(pts) - 1):
        d = seg_dist(pts[i][0], pts[i][1], ax, az, bx, bz)
        if d > dmax:
            idx, dmax = i, d
    if dmax > eps:
        left = rdp(pts[:idx + 1], eps)
        right = rdp(pts[idx:], eps)
        return left[:-1] + right
    return [pts[0], pts[-1]]


def ring_area(pts):
    s = 0.0
    for i in range(len(pts)):
        x1, z1 = pts[i]
        x2, z2 = pts[(i + 1) % len(pts)]
        s += x1 * z2 - x2 * z1
    return abs(s) * 0.5


def parse_num(v):
    try:
        return float(str(v).split(";")[0].replace("m", "").strip())
    except Exception:
        return None


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--half-width", type=float, default=170.0)
    a = ap.parse_args()
    hw = a.half_width
    print("fetch OSRM route ...")
    osrm_raw = json.loads(get(OSRM, timeout=60))
    rt = osrm_raw["routes"][0]
    coords = rt["geometry"]["coordinates"]  # lon, lat
    lat0 = sum(c[1] for c in coords) / len(coords)
    lon0 = sum(c[0] for c in coords) / len(coords)
    route_geo = [(round(c[0], 6), round(c[1], 6)) for c in coords]
    route = [project(lat, lon, lat0, lon0) for lon, lat in route_geo]
    # 按 1.2 m 简化几何，再按累计距离保留（与原始距离误差可忽略）
    route_s = rdp(route, 1.2)
    cum = [0.0]
    for i in range(1, len(route_s)):
        cum.append(cum[-1] + math.hypot(route_s[i][0] - route_s[i - 1][0], route_s[i][1] - route_s[i - 1][1]))
    route_len = cum[-1]
    print(f"route {route_len:.0f} m, {len(route_s)} pts (raw {len(route)} pts)")
    # 分段路名
    segments = []
    for st in rt["legs"][0]["steps"]:
        name = (st.get("name") or "").strip()
        if not name:
            name = "无名支路"
        if segments and segments[-1]["name"] == name:
            segments[-1]["dist"] += st["distance"]
        else:
            segments.append({"name": name, "dist": round(st["distance"]), "maneuver": st.get("maneuver", {}).get("type", "")})

    # 分块抓 OSM：按路线围盒切 8 段，每块略大于 1 km，块间重叠 0.0008°
    lons = [c[0] for c in route_geo]
    lats = [c[1] for c in route_geo]
    w0, e0 = min(lons) - hw / 95000.0, max(lons) + hw / 95000.0
    s0, n0 = min(lats) - hw / 110540.0, max(lats) + hw / 110540.0
    nx = max(4, int(math.ceil((e0 - w0) / 0.0085)))
    boxes = []
    step = (e0 - w0) / nx
    for i in range(nx):
        w = w0 + i * step - 0.001
        e = w0 + (i + 1) * step + 0.001
        boxes.append((w, s0 - 0.0008, e, n0 + 0.0008))

    nodes = {}
    ways = {}
    fetched = 0
    for bi, (w, s, e, n) in enumerate(boxes):
        url = OSM_API.format(w=f"{w:.6f}", s=f"{s:.6f}", e=f"{e:.6f}", n=f"{n:.6f}")
        try:
            xml = get(url, timeout=120)
        except Exception as ex:
            print(f"  box {bi + 1}/{nx} FAILED: {ex}", file=sys.stderr)
            continue
        fetched += 1
        root = ET.fromstring(xml)
        for el in root.findall("node"):
            nid = el.get("id")
            if nid not in nodes:
                nodes[nid] = (float(el.get("lat")), float(el.get("lon")))
        for el in root.findall("way"):
            wid = el.get("id")
            if wid in ways:
                continue
            tags = {t.get("k"): t.get("v") for t in el.findall("tag")}
            refs = [nd.get("ref") for nd in el.findall("nd")]
            if len(refs) >= 2:
                ways[wid] = (refs, tags)
        print(f"  box {bi + 1}/{nx}: {len(nodes)} nodes, {len(ways)} ways")
        time.sleep(1.1)  # 遵守 OSM API 使用礼仪

    # 分类抽取
    buildings, roads, greens, waters = [], [], [], []
    for wid, (refs, tags) in ways.items():
        if not all(r in nodes for r in refs):
            continue
        pts_ll = [nodes[r] for r in refs]
        pts = [project(la, lo, lat0, lon0) for la, lo in pts_ll]
        closed = refs[0] == refs[-1]
        ring = pts[:-1] if closed and len(pts) > 2 else pts
        cx = sum(p[0] for p in ring) / len(ring)
        cz = sum(p[1] for p in ring) / len(ring)
        b = tags.get("building")
        hw_tag = tags.get("highway")
        nat = tags.get("natural")
        lei = tags.get("leisure")
        lu = tags.get("landuse")
        wm = tags.get("waterway")
        is_area = tags.get("area") == "yes" or closed
        if b and len(ring) >= 3:
            if poly_dist(ring, route) > hw + 55:
                continue
            area = ring_area(ring)
            if area < 24 or area > 60000:
                continue
            h = parse_num(tags.get("height")) or parse_num(tags.get("building:height"))
            levels = parse_num(tags.get("building:levels"))
            if h is None:
                h = (levels if levels else 9) * 3.1 + 1.2
            h = max(4.5, min(140.0, h))
            rr = rdp(ring + [ring[0]], 0.65)
            if len(rr) < 4:
                continue
            rr = rr[:-1]
            if ring_area(rr) < 20:
                continue
            kind = "residential"
            if h >= 28:
                kind = "tower"
            elif b in ("commercial", "office", "retail", "hotel", "mall", "industrial"):
                kind = "commercial"
            elif b in ("house", "terrace", "hut"):
                kind = "village"
            name = tags.get("name") or ""
            buildings.append({"c": [round(v, 1) for p in rr for v in p], "h": round(h, 1), "k": kind, "n": name[:24], "t": tags.get("building", "yes")})
        elif hw_tag and len(pts) >= 2:
            if poly_dist(pts, route) > hw + 10:
                continue
            if hw_tag in ("footway", "path", "steps", "pedestrian", "corridor"):
                w = 2.2
                rk = "foot"
            elif hw_tag in ("cycleway", "track"):
                w = 2.8
                rk = "cycle"
            elif hw_tag in ("primary", "trunk", "motorway"):
                w = max(12.0, (parse_num(tags.get("lanes")) or 3) * 3.3)
                rk = "arterial"
            elif hw_tag in ("secondary", "tertiary"):
                w = max(8.0, (parse_num(tags.get("lanes")) or 2) * 3.2)
                rk = "street"
            else:
                w = max(5.0, (parse_num(tags.get("lanes")) or 1) * 3.2 + 1.6)
                rk = "lane"
            name = tags.get("name") or tags.get("name:zh") or ""
            if not name and rk == "foot":
                continue
            # 只保留主要靠路线 85 m 内且长度 > 12 m 的道路中心线
            ln = sum(math.hypot(pts[i][0] - pts[i - 1][0], pts[i][1] - pts[i - 1][1]) for i in range(1, len(pts)))
            if ln < 12 and rk == "foot":
                continue
            rr = rdp(pts, 1.4)
            roads.append({"c": [round(v, 1) for p in rr for v in p], "w": round(w, 1), "k": rk, "n": name[:22], "o": 1 if tags.get("bridge") else 0})
        elif (lei in ("park", "garden", "pitch") or lu in ("grass", "forest", "recreation_ground") or nat == "wood") and closed and len(ring) >= 3:
            if poly_dist(ring, route) > hw + 100:
                continue
            area = ring_area(ring)
            if area < 80 or area > 250000:
                continue
            rr = rdp(ring + [ring[0]], 1.5)
            if len(rr) >= 4:
                greens.append({"c": [round(v, 1) for p in rr[:-1] for v in p], "k": "park" if lei in ("park", "garden") else "green"})
        elif (nat == "water" or wm == "riverbank") and closed and len(ring) >= 3:
            if poly_dist(ring, route) > hw + 150:
                continue
            if ring_area(ring) < 120:
                continue
            rr = rdp(ring + [ring[0]], 1.5)
            if len(rr) >= 4:
                waters.append({"c": [round(v, 1) for p in rr[:-1] for v in p]})

    # 去重、排序，保证输出稳定
    buildings.sort(key=lambda b: (-b["h"], b["c"][0], b["c"][1]))
    roads.sort(key=lambda r: (-len(r["c"]), r["n"]))
    out = {
        "version": 1,
        "generated": datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
        "sources": ["© OpenStreetMap contributors (ODbL 1.0)", "OSRM demo server (BSD-2-Clause)"],
        "origin": {"lat": round(lat0, 6), "lon": round(lon0, 6)},
        "route": {
            "name": "车公庙地铁站-B口 → 白石洲地铁站-B口",
            "distance": round(route_len, 1),
            "osrmDistance": round(rt["distance"], 1),
            "osrmDuration": round(rt["duration"]),
            "points": [round(v, 1) for p in route_s for v in p],
            "cum": [round(v, 1) for v in cum],
            "geo": [v for c in route_geo for v in c],
            "segments": segments,
            "start": {"name": "车公庙地铁站-B口", "lat": 22.535947, "lon": 114.027189},
            "end": {"name": "白石洲地铁站-B口", "lat": 22.539656, "lon": 113.966875},
        },
        "counts": {"buildings": len(buildings), "roads": len(roads), "greens": len(greens), "waters": len(waters), "boxes": fetched},
        "buildings": buildings, "roads": roads, "greens": greens, "waters": waters,
    }
    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    tmp = OUT + ".tmp"
    with open(tmp, "w", encoding="utf-8", newline="\n") as f:
        json.dump(out, f, ensure_ascii=False, separators=(",", ":"))
    os.replace(tmp, OUT)
    print(f"wrote {OUT} {os.path.getsize(OUT) / 1024:.0f} KB; counts {out['counts']}")


if __name__ == "__main__":
    main()