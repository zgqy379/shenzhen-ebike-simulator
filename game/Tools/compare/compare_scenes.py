#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""逐物体比对：M0 硬编码生成 vs JSON 驱动生成。

用法：
    python game/Tools/compare/compare_scenes.py \
        --m0 game/Logs/m0-objects.json \
        --segment game/Logs/segment-objects.json \
        --out game/Logs/scene-compare.md

输入是两份同格式的清单（由 M0SceneBuilder / SegmentSceneBuilder 在引擎里导出）：
    {"source": "...", "objects": [{"name","group","pos":[x,y,z],"scale":[x,y,z],"rot":[x,y,z]}]}

输出 Markdown 差异清单 + 同名 JSON，便于逐条核对。
"""

import argparse
import json
import os
import sys
from collections import OrderedDict


def load(path):
    with open(path, "r", encoding="utf-8") as f:
        return json.load(f)


def index_by_name(doc):
    out = OrderedDict()
    for o in doc.get("objects", []):
        out[o["name"]] = o
    return out


def diff_vec(a, b, eps):
    d = []
    for x, y in zip(a, b):
        d.append(abs(float(x) - float(y)))
    return max(d) if d else 0.0


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--m0", required=True)
    ap.add_argument("--segment", required=True)
    ap.add_argument("--out", required=True)
    ap.add_argument("--json-out", default=None)
    ap.add_argument("--eps", type=float, default=1e-4)
    args = ap.parse_args()

    m0 = load(args.m0)
    seg = load(args.segment)
    m0i = index_by_name(m0)
    segi = index_by_name(seg)

    only_m0 = [n for n in m0i if n not in segi]
    only_seg = [n for n in segi if n not in m0i]

    equal = []
    mismatched = []
    for name, a in m0i.items():
        if name not in segi:
            continue
        b = segi[name]
        dp = diff_vec(a["pos"], b["pos"], args.eps)
        ds = diff_vec(a["scale"], b["scale"], args.eps)
        dr = diff_vec(a["rot"], b["rot"], args.eps)
        worst = max(dp, ds, dr)
        if worst <= args.eps:
            equal.append(name)
        else:
            mismatched.append({
                "name": name,
                "group": a.get("group"),
                "posDelta": dp,
                "scaleDelta": ds,
                "rotDelta": dr,
                "m0": {"pos": a["pos"], "scale": a["scale"], "rot": a["rot"]},
                "segment": {"pos": b["pos"], "scale": b["scale"], "rot": b["rot"]},
                "groupMismatch": a.get("group") != b.get("group"),
            })

    groups = OrderedDict()
    for name, a in m0i.items():
        g = a.get("group", "?")
        entry = groups.setdefault(g, {"m0": 0, "segment": 0, "equal": 0, "mismatched": 0})
        entry["m0"] += 1
        if name in segi:
            entry["segment"] += 1
            if name in equal:
                entry["equal"] += 1
            else:
                entry["mismatched"] += 1

    verdict = "等价" if (not only_m0 and not only_seg and not mismatched) else "存在差异"

    lines = []
    lines.append("# M0 ↔ JSON 驱动 逐物体比对")
    lines.append("")
    lines.append("- M0 清单：`%s`（来源 %s，%d 个物体）" % (args.m0, m0.get("source"), len(m0i)))
    lines.append("- 路段清单：`%s`（来源 %s，%d 个物体）" % (args.segment, seg.get("source"), len(segi)))
    lines.append("- 比对容差：%g（位置/缩放/旋转各自按分量取绝对差）" % args.eps)
    lines.append("- **结论：%s**" % verdict)
    lines.append("")
    lines.append("| 指标 | 数量 |")
    lines.append("| --- | --- |")
    lines.append("| 完全一致（位置+尺寸+旋转） | %d |" % len(equal))
    lines.append("| 有差异 | %d |" % len(mismatched))
    lines.append("| 只在 M0 | %d |" % len(only_m0))
    lines.append("| 只在 JSON 路段 | %d |" % len(only_seg))
    lines.append("")
    lines.append("## 分组统计")
    lines.append("")
    lines.append("| 组 | M0 | JSON 路段 | 一致 | 有差异 |")
    lines.append("| --- | --- | --- | --- | --- |")
    for g, e in groups.items():
        lines.append("| %s | %d | %d | %d | %d |" % (g, e["m0"], e["segment"], e["equal"], e["mismatched"]))
    lines.append("")

    if mismatched:
        lines.append("## 差异明细")
        lines.append("")
        for m in mismatched:
            lines.append("### %s（组 %s）" % (m["name"], m["group"]))
            lines.append("")
            lines.append("- 位置差 %g / 尺寸差 %g / 旋转差 %g" % (m["posDelta"], m["scaleDelta"], m["rotDelta"]))
            lines.append("- M0：pos=%s scale=%s rot=%s" % (m["m0"]["pos"], m["m0"]["scale"], m["m0"]["rot"]))
            lines.append("- JSON：pos=%s scale=%s rot=%s" % (m["segment"]["pos"], m["segment"]["scale"], m["segment"]["rot"]))
            lines.append("")

    if only_m0:
        lines.append("## 只在 M0 里有的物体")
        lines.append("")
        for n in only_m0:
            lines.append("- %s" % n)
        lines.append("")

    if only_seg:
        lines.append("## 只在 JSON 路段里有的物体")
        lines.append("")
        for n in only_seg:
            lines.append("- %s" % n)
        lines.append("")

    text = "\n".join(lines) + "\n"
    outdir = os.path.dirname(os.path.abspath(args.out))
    if outdir and not os.path.isdir(outdir):
        os.makedirs(outdir)
    with open(args.out, "w", encoding="utf-8", newline="\n") as f:
        f.write(text)

    json_path = args.json_out or (os.path.splitext(args.out)[0] + ".json")
    with open(json_path, "w", encoding="utf-8", newline="\n") as f:
        json.dump({
            "verdict": verdict,
            "eps": args.eps,
            "counts": {
                "m0": len(m0i),
                "segment": len(segi),
                "equal": len(equal),
                "mismatched": len(mismatched),
                "onlyM0": len(only_m0),
                "onlySegment": len(only_seg),
            },
            "groups": groups,
            "mismatched": mismatched,
            "onlyM0": only_m0,
            "onlySegment": only_seg,
        }, f, ensure_ascii=False, indent=2)

    print("[compare] 结论：%s；一致 %d，差异 %d，仅 M0 %d，仅路段 %d" %
          (verdict, len(equal), len(mismatched), len(only_m0), len(only_seg)))
    print("[compare] 报告：%s" % args.out)
    print("[compare] 明细：%s" % json_path)
    return 0 if verdict == "等价" else 2


if __name__ == "__main__":
    sys.exit(main())
