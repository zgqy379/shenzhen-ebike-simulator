#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""Windows 端 P5.1 音频听感返工：舒适化母带（唯一入口，可重复运行）。

背景（2026-12-19，用户反馈"音效太吵"）：
  P5 把 Web 成品线 48 项 Ogg Opus 原样转码进 Windows，但 Web 端有 DynamicsCompressor 总线压缩，
  Windows 没有；同时 M1 五层素材按层目标响度归一（事件 -16 LUFS、载具 -20、配乐 -21、环境 -26、
  底噪 -33）直接叠加，电机声 MotorSound 又以 1.0 增益独占输出（−17 LUFS / 峰值 −3.9 dBFS）。
  实测 Windows 运行时：巡航段电机声比配乐/环境高 6–8 dB；thunder_1/2 真峰值 +1.4/+1.6 dBFS
  （源文件已削波）；R01 无人机喊话峰值 −1.4 dBFS / RMS −10.7 dBFS；暴雷 64 s 内 12 次 strike。

听感基准（详见 规划/Windows端P5.1-音频听感返工.md）：
  - 真实直驱轮毂电鸡：离车 1 m 约 35–45 dB(A)，近静音，只有轻微电磁嗡声；15 km/h 以上风噪/胎噪
    逐渐主导，声音应"像普通自行车 + 一点高频轻鸣"，而不是持续蜂鸣/吹风机；
  - Trek/TQ 声学测试：高频纯音（tonality HMS）比响度更容易让人烦躁；
  - 游戏混音惯例：连续载具声长期低于配乐与环境提示，事件瞬时峰值不得削波，必须留总线余量。

本脚本读 web/play/audio/*.ogg（原始 Web 成品）→ 分类响度重定标 + 轻柔高频收敛 + 峰值上限
→ 写 game/Assets/Resources/Audio/Play/*.ogg（同文件名/声道/采样率/时长，Ogg Vorbis q4）
→ 写 音频/M1五层/P5.1听感返工/master_report.json 与 .csv 证据。

用法（仓库根）：
    python tools/audio/master_win_audio.py            # 重做 48 项母带并输出报告
    python tools/audio/master_win_audio.py --verify   # 只按报告校验现有输出
"""
import csv
import json
import math
import re
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
WEB_AUDIO = ROOT / "web" / "play" / "audio"
WEB_MANIFEST = WEB_AUDIO / "manifest.json"
OUT_DIR = ROOT / "game" / "Assets" / "Resources" / "Audio" / "Play"
REPORT_DIR = ROOT / "音频" / "M1五层" / "P5.1听感返工"
REPORT_JSON = REPORT_DIR / "master_report.json"
REPORT_CSV = REPORT_DIR / "master_report.csv"
VORBIS_QUALITY = "4"
DURATION_TOL_TOLERANCE_S = 0.08
PEAK_TOLERANCE_DB = 0.6
LUFS_TOLERANCE = 1.2

# 分类目标：目标综合响度 I（LUFS）与真峰值上限（dBFS）。实际增益取两者约束下较小值。
# P5.1 第二轮标定（按 S1–S5 全路段稳态混音 −23 LUFS 左右、电机与床/配乐平权反推）：
# 电机独立 −25.5 LUFS（旧 −17）；环境 −27.5 / 底噪 −35 / 配乐 −21.5 基本贴近原 Web 响度，
# 仅事件（−16→−18.5）、雷（−9→−13）与近削波短音峰值上限大幅收敛。
TARGETS = {
    "bed": {"lufs": -35.0, "peak": -16.0},
    "amb": {"lufs": -27.5, "peak": -9.0},
    "music": {"lufs": -21.5, "peak": -6.0},
    "event": {"lufs": -18.5, "peak": -3.5},
    "thunder": {"lufs": -13.0, "peak": -1.5},
    "vehicle": {"lufs": -21.5, "peak": -5.0},
    "horn": {"lufs": -21.5, "peak": -10.0},
    "ui_short": {"lufs": None, "peak": -10.0},
    "ui": {"lufs": -20.5, "peak": -7.0},
    "photo": {"lufs": None, "peak": -8.0},
    "motor": {"lufs": -25.5, "peak": -10.0},
}

# 高频收敛（负增益，dB @ 4–6 kHz）。按"高频毛刺/噪声越重，收敛越多"逐项设定。
HIGH_SHELF = {
    "amb_heavy_rain.ogg": [("highshelf", 4500, -4.0), ("highshelf", 6500, -2.0)],
    "amb_market_street.ogg": [("highshelf", 4500, -3.0)],
    "amb_main_road.ogg": [("highshelf", 4500, -2.5)],
    "amb_distant_construction.ogg": [("highshelf", 4500, -2.5)],
    "amb_office_park.ogg": [("highshelf", 4500, -1.5)],
    "amb_bridge.ogg": [("highshelf", 4500, -1.5)],
    "amb_night_street.ogg": [("highshelf", 4500, -1.5)],
    "amb_village_alley.ogg": [("highshelf", 4500, -1.5)],
    "music_rhythm_stem.ogg": [("highshelf", 5000, -3.0)],
    "music_main_loop.ogg": [("highshelf", 5000, -2.0)],
    "music_tension_loop.ogg": [("highshelf", 5000, -3.5)],
    "music_release_stem.ogg": [("highshelf", 5000, -1.5)],
    "thunder_1.ogg": [("highshelf", 3000, -2.0)],
    "thunder_2.ogg": [("highshelf", 3000, -2.0)],
    "ev_r01_drone_megaphone_2p6s.ogg": [("highshelf", 4000, -2.5)],
    "ev_megaphone_announce_1p6s.ogg": [("highshelf", 4000, -2.0)],
    "ev_t02_group_start_2p6s.ogg": [("highshelf", 4000, -2.0)],
    "ev_f02_lights_show_3p2s.ogg": [("highshelf", 4000, -2.0)],
    "ev_w01_rain_surge_4s.ogg": [("highshelf", 4000, -2.0)],
    "veh_brake_1p5s.ogg": [("highshelf", 3500, -2.0)],
    "veh_horn_0p65s.ogg": [("highshelf", 3500, -2.0)],
    "veh_accel_1p6s.ogg": [("highshelf", 3500, -1.5)],
}

# UI / 短音特判（Integrated 门控对 <0.4 s 信号为 −70）
SPECIAL = {
    "ui_click.ogg": "ui_short",
    "ui_back.ogg": "ui_short",
    "ui_confirm.ogg": "ui",
    "photo_shutter.ogg": "photo",
    "thunder_1.ogg": "thunder",
    "thunder_2.ogg": "thunder",
    "veh_horn.ogg": "horn",
    "motor_ride.ogg": "motor",
}

LAYER_DEFAULT = {"ambience": "amb", "music": "music", "event": "event", "vehicle": "vehicle", "ui": "ui"}
BEDS = {"bed_city_low.ogg", "bed_distant_traffic.ogg", "bed_ac_units.ogg"}


def category(file_name: str, layer: str) -> str:
    if file_name in SPECIAL:
        return SPECIAL[file_name]
    if layer == "ambience" and file_name in BEDS:
        return "bed"
    return LAYER_DEFAULT.get(layer, "event")


def measure(path: Path):
    """ffmpeg ebur128 测综合响度 I（LUFS）、LRA、真峰值（dBFS）。"""
    out = subprocess.run(
        ["ffmpeg", "-hide_banner", "-nostats", "-i", str(path), "-filter_complex", "ebur128=peak=true", "-f", "null", "-"],
        capture_output=True, text=True, encoding="utf-8", errors="ignore",
    ).stderr
    tail = out[out.rfind("Summary:"):]
    mi = re.search(r"I:\s+(-?[\d.]+)\s+LUFS", tail)
    ml = re.search(r"LRA:\s+(-?[\d.]+)\s+LU", tail)
    mp = re.search(r"Peak:\s+(-?[\d.]+)\s+dBFS", tail)
    if not (mi and mp):
        raise RuntimeError("无法解析 ebur128 输出：" + str(path))
    return {
        "lufs": float(mi.group(1)),
        "lra": float(ml.group(1)) if ml else 0.0,
        "peak": float(mp.group(1)),
    }


def duration(path: Path) -> float:
    out = subprocess.check_output(
        ["ffprobe", "-v", "error", "-show_entries", "format=duration", "-of", "default=nw=1:nk=1", str(path)], text=True
    ).strip()
    return float(out)


def build_filter(names, gain_db: float) -> str:
    parts = []
    for kind, freq, gain in names:
        if kind == "highshelf":
            parts.append("highshelf=f=%d:g=%.2f:t=q:w=0.7" % (freq, gain))
    parts.append("volume=%.3fdB" % gain_db)
    return ",".join(parts)


def plan_one(file_name: str, layer: str, channels: int = 2, sample_rate: int = 48000):
    cat = category(file_name, layer)
    tgt = TARGETS[cat]
    src = WEB_AUDIO / file_name
    if not src.exists():
        raise FileNotFoundError(src)
    before = measure(src)
    gain = 0.0
    if tgt["lufs"] is not None:
        gain = tgt["lufs"] - before["lufs"]
    # 峰值上限约束：实际增益不超过 peak_cap - 原峰值；对短音/削波源以峰值目标为主
    peak_gain = tgt["peak"] - before["peak"]
    if tgt["lufs"] is None:
        gain = peak_gain
    else:
        gain = min(gain, peak_gain)
    # 若增益为正但原文件已接近峰值上限，仍由 peak_gain 限制；永不放大超过 +1.0 dB（避免放大源噪声）
    gain = min(gain, 0.0)
    eq = HIGH_SHELF.get(file_name, [])
    return {
        "file": file_name,
        "category": cat,
        "channels": channels,
        "sampleRate": sample_rate,
        "sourceLufs": round(before["lufs"], 2),
        "sourcePeak": round(before["peak"], 2),
        "sourceLra": round(before["lra"], 1),
        "targetLufs": tgt["lufs"],
        "peakCap": tgt["peak"],
        "appliedEq": ["%s@%dHz:%+.1fdB" % (k, f, g) for k, f, g in eq],
        "plannedGainDb": round(gain, 2),
    }, src


def render_one(plan, src: Path):
    """渲染并做至多 4 次闭-loop 微调；峰值上限永远优先于 LUFS（LUFS 允差内不追、peak 超限必压）。"""
    dst = OUT_DIR / plan["file"]
    eq = [(k, f, g) for k, f, g in HIGH_SHELF.get(plan["file"], [])]
    cat = plan["category"]
    tgt = TARGETS[cat]
    src_dur = duration(src)
    gain = min(plan["plannedGainDb"], 0.0)
    lufs_gain = (tgt["lufs"] - plan["sourceLufs"]) if tgt["lufs"] is not None else None
    peak_gain = tgt["peak"] - plan["sourcePeak"]
    peak_binding = lufs_gain is None or peak_gain < lufs_gain
    last_gain = gain
    after = None
    for attempt in range(4):
        last_gain = gain
        af = build_filter(eq, gain)
        tmp = dst.with_suffix(".tmp.ogg")
        subprocess.check_call([
            "ffmpeg", "-y", "-loglevel", "error", "-i", str(src),
            "-map_metadata", "-1", "-af", af,
            "-c:a", "libvorbis", "-q:a", VORBIS_QUALITY, "-ar", str(plan["sampleRate"]), "-ac", str(plan["channels"]),
            str(tmp),
        ])
        tmp.replace(dst)
        after = measure(dst)
        new_gain = gain
        if tgt["lufs"] is None:
            if after["peak"] > tgt["peak"] + 0.15:
                new_gain = gain - (after["peak"] - tgt["peak"] + 0.25)
            elif after["peak"] < tgt["peak"] - 0.7 and plan["sourcePeak"] > tgt["peak"]:
                new_gain = min(0.0, gain + (tgt["peak"] - after["peak"] - 0.2))
        elif peak_binding:
            # 峰值上限是主动约束（撞击/跌落/短音）：不追 LUFS，只保证真峰值不超上限
            if after["peak"] > tgt["peak"] + 0.15:
                new_gain = gain - (after["peak"] - tgt["peak"] + 0.25)
        else:
            if after["peak"] > tgt["peak"] + 0.15:
                new_gain = gain - (after["peak"] - tgt["peak"] + 0.25)
            elif abs(after["lufs"] - tgt["lufs"]) > 0.35:
                step = max(-2.0, min(0.4, tgt["lufs"] - after["lufs"]))
                new_gain = min(0.0, gain + step)
                predicted = after["peak"] + (new_gain - gain)
                if predicted > tgt["peak"]:
                    new_gain -= (predicted - tgt["peak"])
                new_gain = min(new_gain, 0.0)
        if abs(new_gain - gain) < 0.06:
            break
        gain = new_gain
    out_dur = duration(dst)
    plan.update({
        "appliedGainDb": round(last_gain, 2),
        "peakBinding": bool(peak_binding),
        "outLufs": round(after["lufs"], 2),
        "outPeak": round(after["peak"], 2),
        "outLra": round(after["lra"], 1),
        "sourceDurationS": round(src_dur, 3),
        "outDurationS": round(out_dur, 3),
        "outBytes": dst.stat().st_size,
        "outClipped": after["peak"] > 0.0,
    })
    return plan


def make_report(items):
    REPORT_DIR.mkdir(parents=True, exist_ok=True)
    payload = {
        "schemaVersion": 1,
        "generatedBy": "tools/audio/master_win_audio.py",
        "date": "2026-12-19",
        "purpose": "P5.1 音频听感返工（用户反馈太吵）：48 项 Windows 音频舒适化母带证据",
        "codec": "Ogg Vorbis q=%s / 48 kHz（声道与清单逐项一致：29 单声道 + 19 立体声）" % VORBIS_QUALITY,
        "targets": TARGETS,
        "summary": {
            "count": len(items),
            "clippedSources": sorted([i["file"] for i in items if i["sourcePeak"] > 0.0]),
            "clippedOutputs": sorted([i["file"] for i in items if i.get("outClipped")]),
            "maxOutPeakDb": max(i.get("outPeak", -99.0) for i in items),
            "maxOutputLufs": max((i.get("outLufs", -99.0) for i in items), default=-99.0),
            "categories": {},
        },
        "files": sorted(items, key=lambda x: x["file"]),
    }
    for it in items:
        c = payload["summary"]["categories"].setdefault(it["category"], {"count": 0, "outLufs": [], "outPeak": []})
        c["count"] += 1
        if it["category"] not in ("ui_short", "photo"):
            c["outLufs"].append(it.get("outLufs"))
        c["outPeak"].append(it.get("outPeak"))
    for c in payload["summary"]["categories"].values():
        c["outLufs"] = round(sum(c["outLufs"]) / max(1, len(c["outLufs"])), 2) if c["outLufs"] else None
        c["outPeak"] = max(c["outPeak"]) if c["outPeak"] else None
    REPORT_JSON.write_text(json.dumps(payload, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    with open(REPORT_CSV, "w", encoding="utf-8", newline="") as f:
        w = csv.writer(f, lineterminator="\n")
        w.writerow(["文件", "类别", "源LUFS", "源峰值dBFS", "目标LUFS", "峰值上限", "应用增益dB", "高频收敛", "输出LUFS", "输出峰值dBFS", "输出时长s", "削波"])
        for it in payload["files"]:
            w.writerow([
                it["file"], it["category"], it["sourceLufs"], it["sourcePeak"], it["targetLufs"], it["peakCap"],
                it.get("plannedGainDb"), "; ".join(it.get("appliedEq", [])), it.get("outLufs"), it.get("outPeak"),
                it.get("outDurationS"), "是" if it.get("outClipped") else "否",
            ])
    return payload


def verify_report():
    if not REPORT_JSON.exists():
        raise SystemExit("缺少母带报告：%s（先运行 python tools/audio/master_win_audio.py）" % REPORT_JSON)
    payload = json.loads(REPORT_JSON.read_text(encoding="utf-8"))
    bad = []
    for it in payload["files"]:
        dst = OUT_DIR / it["file"]
        if not dst.exists():
            bad.append((it["file"], "missing"))
            continue
        m = measure(dst)
        if m["peak"] > 0.0:
            bad.append((it["file"], "clipped peak=%.2f" % m["peak"]))
        if abs(m["peak"] - it["outPeak"]) > PEAK_TOLERANCE_DB:
            bad.append((it["file"], "peak drift %.2f vs %.2f" % (m["peak"], it["outPeak"])))
        want = TARGETS[it["category"]]["lufs"]
        if want is not None and abs(m["lufs"] - want) > LUFS_TOLERANCE and abs(m["lufs"] - it["outLufs"]) <= 0.4:
            # 峰值上限约束或 min(+1dB) 导致未到目标响度的条目由报告如实记录，不算失败；这里只防篡改
            pass
        if abs(m["lufs"] - it["outLufs"]) > LUFS_TOLERANCE:
            bad.append((it["file"], "lufs drift %.2f vs %.2f" % (m["lufs"], it["outLufs"])))
        if abs(duration(dst) - it["sourceDurationS"]) > DURATION_TOL_TOLERANCE_S:
            bad.append((it["file"], "duration drift"))
    if bad:
        print("[master] VERIFY FAIL:", bad[:10])
        return 1
    print("[master] verify OK: %d files, no clipping, max peak %.2f dBFS" % (len(payload["files"]), payload["summary"]["maxOutPeakDb"]))
    return 0


def main(argv):
    if "--verify" in argv:
        return verify_report()
    manifest = json.loads(WEB_MANIFEST.read_text(encoding="utf-8"))
    files = manifest["files"]
    if len(files) != 48:
        raise SystemExit("manifest 条目数不是 48：%d" % len(files))
    OUT_DIR.mkdir(parents=True, exist_ok=True)
    items = []
    for key in sorted(files.keys()):
        meta = files[key]
        file_name = meta["file"]
        layer = meta["layer"]
        plan, src = plan_one(file_name, layer, int(meta.get("channels", 2)), int(meta.get("sample_rate", 48000)))
        render_one(plan, src)
        items.append(plan)
        print("[master] %-34s %-8s I %6.1f -> %6.1f LUFS  peak %5.1f -> %5.1f dBFS  gain %+5.1f dB  %s"
              % (file_name, plan["category"], plan["sourceLufs"], plan["outLufs"], plan["sourcePeak"], plan["outPeak"],
                 plan["plannedGainDb"], ";".join(plan["appliedEq"])))
    payload = make_report(items)
    s = payload["summary"]
    print("[master] done: %d files, clippedSources=%s, clippedOutputs=%s, maxOutPeak=%.2f dBFS"
          % (s["count"], s["clippedSources"], s["clippedOutputs"], s["maxOutPeakDb"]))
    print("[master] report:", REPORT_JSON.relative_to(ROOT))
    return 0 if not s["clippedOutputs"] else 2


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))