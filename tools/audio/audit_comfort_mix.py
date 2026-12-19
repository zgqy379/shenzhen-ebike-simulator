#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""P5.1 音频听感返工：骑行五段稳态混音与极端叠加审计。

按 AudioDirector 的真实权重（S1–S5 配乐/环境权重、Master=0.85、MUS=0.82、AMB=0.90、VEH=0.92、
SFX=0.95、LAY=0.92）用 ffmpeg 把 Windows 已母带化的 48 项 Ogg 与新版 MotorSound 巡航段（25 km/h，
ride_40s.wav 17–22 s）做无归一 amix，再用 ebur128 测综合响度/真峰值，输出可复核 JSON：
    音频/M1五层/P5.1听感返工/mix_report.json

判定（按用户"太吵"反馈与真实轮毂电机基准定的舒适档）：
  - 五段稳态骑行混音 I ∈ [−28.5, −22.5] LUFS，真峰值 ≤ −10 dBFS（电机不再压过床/配乐）；
  - 电机 25 km/h 独立 I ∈ [−27.0, −24.0] LUFS，真峰值 ≤ −11 dBFS；
  - 雷声素材真峰值 ≤ −1.5 dBFS（旧 +1.4/+1.6 削波已消除）；
  - 极端叠加（S3 骑行 + R01 无人机 + 喊话 + 雷击 + 刹车/碰撞事件峰值）真峰值 ≤ −1.0 dBFS，不削波。

用法：python tools/audio/audit_comfort_mix.py
"""
import json
import re
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
PLAY = ROOT / "game" / "Assets" / "Resources" / "Audio" / "Play"
MANIFEST = ROOT / "game" / "Assets" / "Config" / "Audio" / "play_audio_manifest.json"
OUT = ROOT / "音频" / "M1五层" / "P5.1听感返工" / "mix_report.json"
MASTER_REPORT = ROOT / "音频" / "M1五层" / "P5.1听感返工" / "master_report.json"
MOTOR_WAV = ROOT / "音频" / "电机声" / "ride_40s.wav"

MASTER = 0.85
MUS = 0.82
AMB = 0.90
VEH = 0.92
SFX = 0.95
LAY = 0.92

MUSIC = {
    "S1": [("musicMain", 0.72), ("musicTension", 0.03), ("musicRhythm", 0.10), ("musicRelease", 0.04)],
    "S2": [("musicMain", 0.72), ("musicTension", 0.06), ("musicRhythm", 0.22), ("musicRelease", 0.02)],
    "S3": [("musicMain", 0.68), ("musicTension", 0.10), ("musicRhythm", 0.34), ("musicRelease", 0.02)],
    "S4": [("musicMain", 0.58), ("musicTension", 0.04), ("musicRhythm", 0.55), ("musicRelease", 0.08)],
    "S5": [("musicMain", 0.50), ("musicTension", 0.03), ("musicRhythm", 0.09), ("musicRelease", 0.58)],
}
AMBIENCE = {
    "S1": [("bedCity", 0.46), ("bedTraffic", 0.20), ("bedAc", 0.42), ("ambMainRoad", 0.16), ("ambNightStreet", 0.22), ("ambOffice", 0.72)],
    "S2": [("bedCity", 0.46), ("bedTraffic", 0.34), ("bedAc", 0.10), ("ambMainRoad", 0.70), ("ambNightStreet", 0.36), ("ambConstruction", 0.20), ("ambOffice", 0.12)],
    "S3": [("bedCity", 0.48), ("bedTraffic", 0.36), ("bedAc", 0.05), ("ambMainRoad", 0.62), ("ambNightStreet", 0.34), ("ambBridge", 0.50), ("ambConstruction", 0.32)],
    "S4": [("bedCity", 0.44), ("bedTraffic", 0.18), ("bedAc", 0.12), ("ambNightStreet", 0.30), ("ambConstruction", 0.10), ("ambMarket", 1.0)],
    "S5": [("bedCity", 0.44), ("bedTraffic", 0.16), ("bedAc", 0.52), ("ambNightStreet", 0.22), ("ambConstruction", 0.08), ("ambVillage", 0.95)],
}


def measure_graph(inputs):
    """inputs: [(path, start, dur, volume, loop)] -> (lufs, lra, peak)"""
    args = ["ffmpeg", "-hide_banner", "-nostats"]
    filt = []
    labels = []
    for i, (path, start, dur, vol, loop) in enumerate(inputs):
        if loop:
            args += ["-stream_loop", "-1", "-i", str(path)]
        else:
            if start > 0:
                args += ["-ss", "%.3f" % start, "-t", "%.3f" % dur, "-stream_loop", "-1", "-i", str(path)]
            else:
                args += ["-i", str(path)]
        dur_total = 30.0
        if start > 0:
            filt.append("[%d:a]volume=%.6f,atrim=0:%.3f,asetpts=PTS-STARTPTS[a%d]" % (i, vol, dur_total, i))
        else:
            filt.append("[%d:a]volume=%.6f,atrim=0:%.3f,asetpts=PTS-STARTPTS[a%d]" % (i, vol, dur_total, i))
        labels.append("[a%d]" % i)
    mix = "".join(labels) + "amix=inputs=%d:normalize=0[mix];[mix]ebur128=peak=true" % len(labels)
    out = subprocess.run(args + ["-filter_complex", ";".join(filt + [mix]), "-f", "null", "-"],
                         capture_output=True, text=True, encoding="utf-8", errors="ignore").stderr
    tail = out[out.rfind("Summary:"):]
    mi = re.search(r"I:\s+(-?[\d.]+)\s+LUFS", tail)
    ml = re.search(r"LRA:\s+(-?[\d.]+)\s+LU", tail)
    mp = re.search(r"Peak:\s+(-?[\d.]+)\s+dBFS", tail)
    if not (mi and mp):
        raise RuntimeError("ffmpeg ebur128 解析失败: " + out[-500:])
    return {"lufs": float(mi.group(1)), "lra": float(ml.group(1)) if ml else 0.0, "peak": float(mp.group(1))}


def main():
    manifest = json.loads(MANIFEST.read_text(encoding="utf-8"))["files"]
    key_file = {k: PLAY / v["file"] for k, v in manifest.items()}
    motor_steady = (MOTOR_WAV, 17.0, 5.0, 1.0, False)

    report = {"schemaVersion": 1, "generatedBy": "tools/audio/audit_comfort_mix.py", "date": "2026-12-19",
              "method": "ffmpeg amix(normalize=0)+ebur128；S1–S5 权重同 AudioDirector，电机用 ride_40s.wav 17–22 s 25 km/h 稳态",
              "sections": {}, "checks": {}}

    for sec in ["S1", "S2", "S3", "S4", "S5"]:
        inputs = []
        for k, w in MUSIC[sec]:
            inputs.append((key_file[k], 0.0, 30.0, MASTER * MUS * w * LAY, True))
        for k, w in AMBIENCE[sec]:
            inputs.append((key_file[k], 0.0, 30.0, MASTER * AMB * w, True))
        inputs.append(motor_steady)
        r = measure_graph(inputs)
        r["withinComfort"] = (-28.5 <= r["lufs"] <= -22.5) and r["peak"] <= -10.0
        report["sections"][sec] = r

    # 电机 25 km/h 独立
    m = measure_graph([motor_steady])
    m["withinTarget"] = (-27.0 <= m["lufs"] <= -24.0) and m["peak"] <= -11.0
    report["motorCruise25Kmh"] = m

    # 极端叠加：S3 骑行 + R01 两件套（sfx 总线增益 0.68 / 0.50，麦克风延迟 0.55s 略）+ 雷击（amb 总线 0.45）+ 碰撞（sfx 0.85）
    extreme = []
    for k, w in MUSIC["S3"]:
        extreme.append((key_file[k], 0.0, 30.0, MASTER * MUS * w * LAY, True))
    for k, w in AMBIENCE["S3"]:
        extreme.append((key_file[k], 0.0, 30.0, MASTER * AMB * w, True))
    extreme.append(motor_steady)
    extreme.append((key_file["evR01Drone"], 0.0, 2.6, MASTER * SFX * 0.68, False))
    extreme.append((key_file["evMegaphone"], 0.0, 2.6, MASTER * SFX * 0.50, False))
    extreme.append((key_file["thunder1"], 0.0, 5.5, MASTER * AMB * 0.45, False))
    extreme.append((key_file["evCollision"], 0.0, 1.4, MASTER * SFX * 0.85, False))
    ex = measure_graph(extreme)
    ex["withinHeadroom"] = ex["peak"] <= -1.0
    report["extremeStack"] = ex

    # 雷声素材峰值（读 master_report）
    mr = json.loads(MASTER_REPORT.read_text(encoding="utf-8"))
    th = {f["file"]: {"sourcePeak": f["sourcePeak"], "outLufs": f["outLufs"], "outPeak": f["outPeak"]}
          for f in mr["files"] if f["category"] == "thunder"}
    report["thunderAssets"] = th
    thunderOk = all(v["outPeak"] <= -1.5 for v in th.values()) and len(th) == 2

    checks = {
        "sectionsComfort": all(v["withinComfort"] for v in report["sections"].values()),
        "motorWithinTarget": m["withinTarget"],
        "thunderPeakSafe": thunderOk,
        "extremeStackHeadroom": ex["withinHeadroom"],
    }
    report["checks"] = checks
    report["pass"] = all(checks.values())
    OUT.parent.mkdir(parents=True, exist_ok=True)
    OUT.write_text(json.dumps(report, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")

    for sec, v in report["sections"].items():
        print("[mix] %s I=%6.1f LUFS  LRA=%4.1f  peak=%6.1f dBFS  ok=%s" % (sec, v["lufs"], v["lra"], v["peak"], v["withinComfort"]))
    print("[mix] motor25 I=%6.1f LUFS  peak=%6.1f dBFS  ok=%s" % (m["lufs"], m["peak"], m["withinTarget"]))
    print("[mix] extremeStack I=%6.1f LUFS  peak=%6.1f dBFS  ok=%s" % (ex["lufs"], ex["peak"], ex["withinHeadroom"]))
    print("[mix] thunder assets:", th)
    print("[mix] checks=%s pass=%s -> %s" % (checks, report["pass"], OUT.relative_to(ROOT)))
    return 0 if report["pass"] else 2


if __name__ == "__main__":
    sys.exit(main())