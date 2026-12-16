#!/usr/bin/env python3
# 把每段 logcat 的 [M1-PERF] 采样与 M0REC 输入标记对齐，输出可复核的时间序列 CSV。
# CSV 列：t_wall, phase, elapsed_s_from_recstart, fps, frameMs, p99Ms, drawCalls, triangles
# 说明：speed/里程来自同目录截图 HUD（见 手感录屏记录.md 的手工读数表），
#       logcat 本身不打 speed；CSV 中的 elapsed_s 用于把 perf 采样对到录屏时间轴。
import csv
import glob
import json
import os
import re
from datetime import datetime, timedelta

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), ".."))
LOGS = os.path.join(ROOT, "logs")
PERF = re.compile(
    r"^(\d\d-\d\d\s+\d\d:\d\d:\d\d\.\d+).*\[M1-PERF\] fps=([\d.]+) frameMs=([\d.]+) "
    r"drawCalls=(-?\d+) triangles=(-?\d+) p99Ms=([\d.]+) low1Fps=([\d.]+) maxMs=([\d.]+)")
MARK = re.compile(r"M0REC\s*:\s*(\d\d:\d\d:\d\d\.\d+)\s+(\S+)")


def parse_time(s, date_hint):
    # 标记时间来自 python stamp()：HH:MM:SS.mmm；logcat 时间：MM-DD HH:MM:SS.mmm
    s = s.strip()
    if len(s) <= 12:  # HH:MM:SS.mmm
        return datetime.strptime(date_hint + " " + s, "%Y-%m-%d %H:%M:%S.%f")
    return datetime.strptime("2026-" + s, "%Y-%m-%d %H:%M:%S.%f")


def build():
    for lf in sorted(glob.glob(os.path.join(LOGS, "*logcat.txt"))):
        base = os.path.basename(lf).replace("-logcat.txt", "")
        timeline_path = os.path.join(LOGS, base + "-timeline.json")
        if not os.path.exists(timeline_path):
            continue
        tl = json.load(open(timeline_path, encoding="utf-8"))
        marks = [(e["event"], e["t"]) for e in tl["events"] if e["event"] != "screenshot"]
        rec = [t for ev, t in marks if ev == "CAPTURE_START" or ev == "REC_START"]
        t0 = parse_time(rec[0], "2026-12-16") if rec else None

        rows = []
        for line in open(lf, encoding="utf-8", errors="replace"):
            m = PERF.match(line)
            if not m:
                continue
            ts = parse_time(m.group(1), "2026-12-16")
            # 推断 phase：取该采样时刻之前最近的标记
            phase = ""
            for ev, tm in marks:
                try:
                    if parse_time(tm, "2026-12-16") <= ts:
                        phase = ev
                except Exception:
                    pass
            rows.append({
                "t_wall": m.group(1),
                "phase": phase,
                "elapsed_s_from_capture": "%.3f" % ((ts - t0).total_seconds() if t0 else 0.0),
                "fps": m.group(2),
                "frameMs": m.group(3),
                "drawCalls": m.group(4),
                "triangles": m.group(5),
                "p99Ms": m.group(6),
                "low1Fps": m.group(7),
                "maxMs": m.group(8),
            })
        # 跳过冷启第一帧窗口（fps≈6、frameMs≈167，属于启动/JIT，不是骑行负载）
        rows = [r for r in rows if float(r["p99Ms"]) < 100.0]
        out = os.path.join(ROOT, base + "-perf-timeseries.csv")
        with open(out, "w", encoding="utf-8", newline="") as f:
            w = csv.DictWriter(f, fieldnames=list(rows[0].keys()) if rows else ["t_wall"])
            w.writeheader()
            w.writerows(rows)
        print(os.path.basename(out), "rows", len(rows))


if __name__ == "__main__":
    build()
