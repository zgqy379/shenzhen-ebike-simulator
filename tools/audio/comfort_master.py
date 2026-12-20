#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""Web 端 P5.1 舒适化母带（W-AUDIO-04 同步，唯一实现）。

与 Windows 端 tools/audio/master_win_audio.py 共用同一套分类目标（TARGETS）与高频收敛表
（HIGH_SHELF）：先压峰值上限、再追分类综合响度，只做衰减不做放大（gain <= 0）。
差别只在输出编码：Windows 端写 Ogg Vorbis q4，这里写 Ogg Opus（Web decodeAudioData 直接解码）。

背景（2026-12-20）：
  Windows 端 2026-12-19 已按用户"太吵"反馈完成 P5.1 听感返工（分类母带 + high-shelf 收敛
  + AudioMasterGuard），但当时只改了 game/ 下的 Windows 资产，web/play/audio/ 仍是旧母带：
  thunder_1/2 真峰值 +1.3/+1.1 dBFS（已削波）、musicRhythm TPK −1.3、motor −18 LUFS 等。
  本模块在 tools/audio/build_web_audio.py 的原始合成/转码之后执行一遍母带，使 Web 与 Windows
  用同一批"已舒适化"资产；PRD 10.5 口径（2026-12-19 听感返工）：连续骑行整体 −24 LUFS ±2，
  事件峰值 ≤ −1 dBFS。

用法（通常不直接运行，由 build_web_audio.py 调用）：
    python tools/audio/comfort_master.py --check   # 只校验现有 web/play/audio 清单的母带结果
"""
import json
import re
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
WEB_AUDIO = ROOT / "web" / "play" / "audio"

# 分类目标：目标综合响度 I（LUFS）与真峰值上限（dBFS）。与 master_win_audio.py 保持一致。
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
    "music_rhythm_stem.ogg": [("highshelf", 5000, -3.0), ("lowshelf", 95, -3.5)],
    "music_main_loop.ogg": [("highshelf", 5000, -2.0)],
    "music_tension_loop.ogg": [("highshelf", 5000, -3.5), ("lowshelf", 95, -4.0)],
    # music_release_stem 2026-12-20 起不加高频收敛：配乐专家实测其 2 kHz 以上能量仅 0.3%，再加 shelf 会更闷
    "music_release_stem.ogg": [],
    "music_lead_stem.ogg": [("highshelf", 6000, -1.0)],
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


def measure(path):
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


def build_filter(names, gain_db: float) -> str:
    parts = []
    for kind, freq, gain in names:
        if kind in ("highshelf", "lowshelf"):
            parts.append("%s=f=%d:g=%.2f:t=q:w=0.7" % (kind, freq, gain))
    parts.append("volume=%.3fdB" % gain_db)
    return ",".join(parts)


def _encode(src: Path, dst: Path, af: str, fmt: str, channels: int, sample_rate: int, bitrate: str):
    if fmt == "opus":
        # libopus 只接受 48k/24k/16k/12k/8kHz（不接受 44.1k）：统一重采样到 48 kHz
        cmd = ["ffmpeg", "-y", "-hide_banner", "-loglevel", "error", "-i", str(src),
               "-map_metadata", "-1", "-af", af,
               "-c:a", "libopus", "-b:a", bitrate, "-vbr", "on", "-application", "audio", "-compression_level", "8",
               "-ar", "48000", "-ac", str(channels), str(dst)]
    elif fmt == "vorbis":
        cmd = ["ffmpeg", "-y", "-hide_banner", "-loglevel", "error", "-i", str(src),
               "-map_metadata", "-1", "-af", af,
               "-c:a", "libvorbis", "-q:a", "4", "-ar", str(sample_rate), "-ac", str(channels), str(dst)]
    else:
        raise ValueError(fmt)
    r = subprocess.run(cmd, capture_output=True, text=True, encoding="utf-8", errors="replace")
    if r.returncode != 0:
        raise RuntimeError("ffmpeg 编码失败 %s: %s" % (dst.name, r.stderr[-400:]))


def master(src, dst, file_name: str, layer: str, fmt: str = "opus", channels: int = 2,
           sample_rate: int = 44100, bitrate: str = "96k", max_attempts: int = 4):
    """把原始素材 src 按 P5.1 分类目标母带并编码到 dst；返回可写入 manifest 的母带记录。"""
    src = Path(src)
    dst = Path(dst)
    dst.parent.mkdir(parents=True, exist_ok=True)
    cat = category(file_name, layer)
    tgt = TARGETS[cat]
    before = measure(src)
    lufs_gain = (tgt["lufs"] - before["lufs"]) if tgt["lufs"] is not None else None
    peak_gain = tgt["peak"] - before["peak"]
    peak_binding = lufs_gain is None or peak_gain < lufs_gain
    gain = peak_gain if lufs_gain is None else min(lufs_gain, peak_gain)
    gain = min(gain, 0.0)  # 永不放大
    eq = list(HIGH_SHELF.get(file_name, []))
    after = None
    for _ in range(max_attempts):
        af = build_filter(eq, gain)
        tmp = dst.with_name(dst.stem + '.tmp' + dst.suffix)
        _encode(src, tmp, af, fmt, channels, sample_rate, bitrate)
        tmp.replace(dst)
        after = measure(dst)
        new_gain = gain
        if tgt["lufs"] is None:
            if after["peak"] > tgt["peak"] + 0.15:
                new_gain = gain - (after["peak"] - tgt["peak"] + 0.25)
            elif after["peak"] < tgt["peak"] - 0.7 and before["peak"] > tgt["peak"]:
                new_gain = min(0.0, gain + (tgt["peak"] - after["peak"] - 0.2))
        elif peak_binding:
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
    return {
        "category": cat,
        "target_lufs": tgt["lufs"],
        "peak_cap_dbfs": tgt["peak"],
        "source_lufs": round(before["lufs"], 2),
        "source_peak_dbfs": round(before["peak"], 2),
        "applied_gain_db": round(gain, 2),
        "applied_eq": ["%s@%dHz:%+.1fdB" % (k, f, g) for k, f, g in eq],
        "out_lufs_i": round(after["lufs"], 2),
        "out_peak_dbfs": round(after["peak"], 2),
        "out_lra": round(after["lra"], 1),
        "peak_binding": bool(peak_binding),
        "comfort_master": "P5.1",
    }


def check_manifest(manifest_path=None):
    """校验 Web 清单：每项都带 comfort_master=P5.1 且无削波（TPK <= -1 dBFS）。"""
    manifest_path = Path(manifest_path) if manifest_path else WEB_AUDIO / "manifest.json"
    m = json.loads(manifest_path.read_text(encoding="utf-8"))
    files = m.get("files", {})
    bad = []
    for key, v in files.items():
        if v.get("comfort_master") != "P5.1":
            bad.append((key, "not mastered"))
            continue
        if v.get("out_peak_dbfs") is None or v["out_peak_dbfs"] > -1.0:
            bad.append((key, "peak %s" % v.get("out_peak_dbfs")))
        if v.get("out_peak_dbfs", -99) > v.get("peak_cap_dbfs", 0) + 0.3:
            bad.append((key, "peak cap exceeded"))
    print("[comfort] manifest=%s files=%d bad=%d" % (manifest_path.name, len(files), len(bad)))
    for b in bad[:12]:
        print("  -", b)
    return 0 if not bad and files else 1


if __name__ == "__main__":
    if "--check" in sys.argv:
        sys.exit(check_manifest())
    print(__doc__)