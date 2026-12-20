#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""Web 声音补强·自动化客观验证（离线侧，2026-12-20）。

替代人工试听，用可复跑的测量回答四个问题：
  1) 资产层：81 项 Ogg Opus 是否全部可解码、经 P5.1 舒适化母带、无削波（TPK ≤ −1 dBFS）、
     分类响度达标、循环接缝连贯；
  2) 事件层：80 个事件 id 是否全部有 EVENT_CUES 映射，cue 引用的资产是否都存在（80/80、零未知资产）；
  3) 混音层：按 web/play/src/audio.js 的权重/总线/压缩/软限幅常量离线复现典型状态（S1–S5 晴/暴雨、
     事件张力、菜单、结算、暂停、拍照、极端叠加、城市线 day/dusk/night/rain），测量整体 LUFS-I、
     最大瞬时响度、真峰值，逐项断言 PRD 10.5：连续骑行整体 −24 LUFS ±2（[−26, −22]）、峰值 ≤ −1 dBFS；
  4) 路段辨识：对 S1–S5 各 30 s 混音提取声学指纹（频段能量 + 频谱质心 + 包络调制），
     留一法最近质心分类 ≥ 60%，作为需求「闭眼听 30 秒能判断所在路段」的机器代理验证
     （不是人耳听感结论，报告中如实标注）。

用法：
  .box-agent-scratch/venv-web3d/Scripts/python.exe tools/audio/analyze_web_audio.py
输出：
  验收/M0/Web声音补强-20261220/audio-analysis.json
  验收/M0/Web声音补强-20261220/mix_report.csv
退出码 0 = 全部断言通过；1 = 有断言失败（逐条打印）。
"""
import csv
import json
import re
import subprocess
import sys
import wave
from pathlib import Path

import numpy as np

ROOT = Path(__file__).resolve().parents[2]
WEB_AUDIO = ROOT / "web" / "play" / "audio"
MANIFEST_PATH = WEB_AUDIO / "manifest.json"
AUDIO_JS = ROOT / "web" / "play" / "src" / "audio.js"
EVENTS_JS = ROOT / "web" / "play" / "src" / "events46.js"
EVID = ROOT / "验收" / "M0" / "Web声音补强-20261220"
TMP = ROOT / ".box-agent-scratch" / "web-audio-analysis"
TMP.mkdir(parents=True, exist_ok=True)

SR = 48000
DUR = 30.0
N = int(SR * DUR)
CORE_EVENTS = ["T01", "T02", "T03", "T04", "R01", "R02", "R05", "R06", "W01", "A05", "F01", "F02"]

EBUR_RE_I = re.compile(r"I:\s+(-?[\d.]+)\s+LUFS")
EBUR_RE_LRA = re.compile(r"LRA:\s+(-?[\d.]+)\s+LU")
EBUR_RE_PEAK = re.compile(r"Peak:\s+(-?[\d.]+)\s+dBFS")
EBUR_RE_M = re.compile(r"M:\s+(-?[\d.]+)\s+S:")


def parse_js_constants():
    """从 audio.js 读取运行时混音常量，杜绝离线模型与产品实现漂移。"""
    src = AUDIO_JS.read_text(encoding="utf-8")
    def num(name):
        m = re.search(r"const\s+%s\s*=\s*(-?[\d.]+)" % re.escape(name), src)
        if not m:
            raise RuntimeError("audio.js 缺少常量 " + name)
        return float(m.group(1))
    caps = re.search(r"const\s+VOICE_CAPS\s*=\s*\{([^}]+)\}", src)
    voice_caps = {k: int(v) for k, v in re.findall(r"(\w+)\s*:\s*(\d+)", caps.group(1))} if caps else {}
    return {
        "MASTER": num("MASTER_LEVEL"), "MUS_BUS": num("MUSIC_BUS_LEVEL"), "AMB_BUS": num("AMB_BUS_LEVEL"),
        "LAYER_X": 0.92, "VEH_BUS": 0.92, "SFX_BUS": 0.95, "UI_BUS": 0.90,
        "RAIN_NOISE_GAIN": num("RAIN_NOISE_GAIN"), "HEAVY_RAIN_WEIGHT": num("HEAVY_RAIN_WEIGHT"),
        "GUARD_THRESHOLD": num("GUARD_THRESHOLD_DB"), "GUARD_KNEE": num("GUARD_KNEE_DB"),
        "GUARD_RATIO": num("GUARD_RATIO"), "GUARD_ATTACK_MS": num("GUARD_ATTACK_S") * 1000.0,
        "GUARD_RELEASE_MS": num("GUARD_RELEASE_S") * 1000.0,
        "GUARD_K": num("GUARD_LINEAR_KNEE"), "GUARD_C": num("GUARD_CEILING"),
        "THUNDER_CUE_GAIN": num("THUNDER_CUE_GAIN"), "VOICE_CAPS": voice_caps,
    }


CONST = parse_js_constants()
P51 = {
    "S1": {"lufs": -25.9, "peak": -13.6}, "S2": {"lufs": -25.8, "peak": -13.4},
    "S3": {"lufs": -25.7, "peak": -13.5}, "S4": {"lufs": -25.4, "peak": -11.8},
    "S5": {"lufs": -24.9, "peak": -12.7}, "extreme": {"lufs": -24.0, "peak": -5.6},
}

CHECKS = []


def check(name, ok, detail=""):
    CHECKS.append({"name": name, "ok": bool(ok), "detail": detail})
    if not ok:
        print("[FAIL] %-46s %s" % (name, detail))


def decode_float(path, sr=SR, ch=2):
    cmd = ["ffmpeg", "-hide_banner", "-nostats", "-loglevel", "error", "-i", str(path),
           "-ar", str(sr), "-ac", str(ch), "-f", "f32le", "-"]
    raw = subprocess.run(cmd, capture_output=True, check=True).stdout
    return np.frombuffer(raw, dtype=np.float32).reshape(-1, ch).astype(np.float64)


def decode_native(path):
    """按原声道/采样率解码（削波与接缝检测用）。"""
    probe = subprocess.run(["ffprobe", "-v", "error", "-show_entries", "stream=channels,sample_rate",
                            "-of", "csv=p=0", str(path)], capture_output=True, text=True).stdout.strip().split(",")
    sr = int(probe[0]); ch = int(probe[1])
    cmd = ["ffmpeg", "-hide_banner", "-nostats", "-loglevel", "error", "-i", str(path),
           "-f", "f32le", "-"]
    raw = subprocess.run(cmd, capture_output=True, check=True).stdout
    return np.frombuffer(raw, dtype=np.float32).reshape(-1, ch).astype(np.float64), sr, ch


def measure_wav(path):
    cmd = ["ffmpeg", "-hide_banner", "-nostats", "-i", str(path), "-filter_complex", "ebur128=peak=true", "-f", "null", "-"]
    out = subprocess.run(cmd, capture_output=True, text=True, encoding="utf-8", errors="ignore").stderr
    tail = out[out.rfind("Summary:"):]
    mi = EBUR_RE_I.search(tail); ml = EBUR_RE_LRA.search(tail); mp = EBUR_RE_PEAK.search(tail)
    mvals = [float(v) for v in EBUR_RE_M.findall(out)]
    return {
        "lufs_i": float(mi.group(1)) if mi else None,
        "lra": float(ml.group(1)) if ml else None,
        "tpk_dbfs": float(mp.group(1)) if mp else None,
        "lufs_m_max": max(mvals) if mvals else None,
    }


def write_wav(path, mix):
    pcm16 = (np.clip(mix, -1.0, 1.0) * 32767.0).astype(np.int16)
    with wave.open(str(path), "wb") as w:
        w.setnchannels(mix.shape[1]); w.setsampwidth(2); w.setframerate(SR)
        w.writeframes(pcm16.tobytes())


# ---------------------------------------------------------------- 1) 资产层
def audit_assets(manifest):
    rows = []
    files = manifest["files"]
    for key, meta in files.items():
        path = WEB_AUDIO / meta["file"]
        ok_exists = path.exists()
        check("asset.exists:%s" % key, ok_exists, str(path))
        if not ok_exists:
            continue
        arr, sr_native, ch = decode_native(path)
        peak = float(np.max(np.abs(arr))) if arr.size else 0.0
        clipped = int(np.sum(np.abs(arr) >= 0.999))
        rms = float(np.sqrt(np.mean(arr ** 2) + 1e-15))
        seam = None
        if meta.get("loop"):
            # 接缝比：首尾样本跳变 / 信号 RMS（与 build_web_audio.seam_ratio_wav 同口径）
            seam = float(np.mean(np.abs(arr[0] - arr[-1])) / max(rms, 1e-9))
            check("loop.seam<=3:%s" % key, seam <= 3.0, "seam=%.2f" % seam)
            check("loop.seam_recorded:%s" % key, meta.get("loop_seam_ratio") is not None, "manifest=%s" % meta.get("loop_seam_ratio"))
        check("asset.decodable_nonzero:%s" % key, arr.shape[0] > 0 and sr_native >= 22050, "n=%d sr=%d ch=%d" % (arr.shape[0], sr_native, ch))
        check("asset.no_clipping:%s" % key, clipped == 0 and peak <= 0.8913, "peak=%.2f dBFS clipped=%d" % (20 * np.log10(max(peak, 1e-9)), clipped))
        check("asset.comfort_mastered:%s" % key, meta.get("comfort_master") == "P5.1", str(meta.get("comfort_master")))
        tpk = meta.get("out_peak_dbfs")
        check("asset.tpk<=-1:%s" % key, tpk is not None and tpk <= -1.0, "tpk=%s" % tpk)
        # 分类目标对账：响度优先，峰值受限时允许峰值触顶
        tgt_l = meta.get("target_lufs"); out_l = meta.get("out_lufs_i"); cap = meta.get("peak_cap_dbfs")
        if tgt_l is not None and out_l is not None:
            # 母带只衰减不放大（gain ≤ 0）：目标响度是上限；未触峰值上限且做过衰减的资产须落在目标 1 LU 内；
            # 源素材本就更轻（gain=0）或触峰值上限的资产允许更轻，但不得高于目标 +0.75 LU
            src_quieter = meta.get("applied_gain_db") is not None and meta.get("applied_gain_db") >= -0.01
            ok_l = (out_l <= tgt_l + 0.75) and (out_l >= tgt_l - 1.0 or bool(meta.get("peak_binding")) or src_quieter)
            check("asset.lufs_target:%s" % key, ok_l, "out=%.1f target=%.1f binding=%s gain=%s" % (out_l, tgt_l, meta.get("peak_binding"), meta.get("applied_gain_db")))
        if cap is not None and tpk is not None:
            check("asset.tpk_cap:%s" % key, tpk <= cap + 0.3, "tpk=%.1f cap=%.1f" % (tpk, cap))
        # 频段能量（4 kHz 以上占比，用于高频毛刺代理）
        mono = arr.mean(axis=1)
        seg = mono[: min(mono.size, 48000 * 8)]
        win = np.hanning(seg.size)
        spec = np.abs(np.fft.rfft(seg * win)) ** 2
        freqs = np.fft.rfftfreq(seg.size, 1.0 / sr_native)
        tot = float(spec.sum() + 1e-18)
        hi_ratio = float(spec[freqs >= 4000].sum() / tot)
        cent = float((spec * freqs).sum() / tot)
        rows.append({
            "key": key, "file": meta["file"], "layer": meta.get("layer"), "loop": bool(meta.get("loop")),
            "duration_s": meta.get("duration_s"), "bytes": meta.get("bytes"), "sr": sr_native, "channels": ch,
            "sample_peak_dbfs": round(20 * np.log10(max(peak, 1e-9)), 2), "clipped_samples": clipped,
            "tpk_dbfs": tpk, "lufs_i": out_l, "target_lufs": tgt_l, "peak_cap_dbfs": cap,
            "category": meta.get("category"), "seam_ratio": None if seam is None else round(seam, 2),
            "centroid_hz": round(cent, 1), "hi4k_ratio": round(hi_ratio, 3),
            "applied_gain_db": meta.get("applied_gain_db"), "applied_eq": meta.get("applied_eq") or [],
        })
    check("manifest.comfort_master=P5.1", manifest.get("comfort_master") == "P5.1", str(manifest.get("comfort_master")))
    return rows


# ---------------------------------------------------------------- 2) 事件覆盖
def audit_event_coverage(manifest):
    src = AUDIO_JS.read_text(encoding="utf-8")
    m = re.search(r"const EVENT_CUES = \{(.*?)\n\};", src, re.S)
    block = m.group(1) if m else ""
    cue_ids = re.findall(r"^\s*([A-Z]\d{2})\s*:", block, re.M)
    ev_src = EVENTS_JS.read_text(encoding="utf-8")
    extra_ids = re.findall(r"^\s{2}([A-Z]\d{2}):\s*mk\(", ev_src, re.M)
    all_ids = list(dict.fromkeys(CORE_EVENTS + extra_ids))
    missing = [i for i in all_ids if i not in cue_ids]
    extra = [i for i in cue_ids if i not in all_ids]
    check("events.total>=80", len(all_ids) >= 80, "total=%d extra_ids=%d" % (len(all_ids), len(extra_ids)))
    check("events.all_mapped", len(missing) == 0, "missing=%s" % ",".join(missing))
    check("events.no_orphan_cue", len(extra) == 0, "orphan=%s" % ",".join(extra))
    # cue -> 资产 key 存在性
    def cue_assets(block_text):
        return re.findall(r"c\('([A-Za-z0-9]+)'", block_text)
    ev_assets = cue_assets(block)
    m2 = re.search(r"const CITY_CUES = \{(.*?)\n\};", src, re.S)
    city_assets = cue_assets(m2.group(1) if m2 else "")
    used = sorted(set(ev_assets + city_assets))
    unknown = [a for a in used if a not in manifest["files"]]
    check("cues.assets_all_exist", len(unknown) == 0, "unknown=%s" % ",".join(unknown))
    # 专属事件资产数（ev* 且在 EVENT_CUES 中使用，不含城市线）
    dedicated = sorted({a for a in ev_assets if a.startswith("ev")})
    check("events.dedicated_asset>=30", len(dedicated) >= 30, "dedicated assets=%d" % len(dedicated))
    # 城市线新增资产
    for k in ("evCityStamp", "evCityRest", "evStingS"):
        check("city.asset:%s" % k, k in manifest["files"] and manifest["files"][k]["file"] in {m["file"] for m in manifest["files"].values()})
    return {"total_events": len(all_ids), "mapped_events": len(cue_ids), "missing": missing, "orphan": extra,
            "cue_asset_refs": len(used), "dedicated_event_assets": dedicated, "unknown_assets": unknown}


# ---------------------------------------------------------------- 3) 离线混音
PCM = {}


def asset_audio(key, manifest):
    if key not in PCM:
        PCM[key] = decode_float(WEB_AUDIO / manifest["files"][key]["file"], SR, 2)
    return PCM[key]


def loop_to(x, n):
    if x.shape[0] == 0:
        return np.zeros((n, 2))
    reps = int(np.ceil(n / x.shape[0]))
    return np.tile(x, (reps, 1))[:n]


def _spectral_filter_noise(noise, ftype, freq, q):
    """FFT 域 RBJ biquad 幅度滤波（替代逐样本 IIR，速度快且频谱等价）。"""
    w0 = 2 * np.pi * freq / SR
    cosw, sinw = np.cos(w0), np.sin(w0)
    alpha = sinw / (2 * q)
    if ftype == "highpass":
        b0, b1, b2 = (1 + cosw) / 2, -(1 + cosw), (1 + cosw) / 2
    elif ftype == "bandpass":
        b0, b1, b2 = alpha, 0.0, -alpha
    else:
        b0, b1, b2 = 1.0, 0.0, -1.0
    a0, a1, a2 = 1 + alpha, -2 * cosw, 1 - alpha
    f = np.fft.rfftfreq(noise.shape[0], 1.0 / SR)
    z = np.exp(-2j * np.pi * f / SR)
    H = (b0 + b1 * z + b2 * z * z) / (a0 + a1 * z + a2 * z * z)
    out = np.empty_like(noise)
    for ch in range(noise.shape[1]):
        out[:, ch] = np.fft.irfft(np.fft.rfft(noise[:, ch]) * H, n=noise.shape[0])
    return out


def synth_rain(rain, duck):
    rng = np.random.default_rng(7)
    noise = rng.uniform(-1, 1, (N, 2))
    noise = _spectral_filter_noise(noise, "highpass", 650.0, 0.5)
    noise = _spectral_filter_noise(noise, "bandpass", 2400.0, 0.42)
    return noise * (CONST["RAIN_NOISE_GAIN"] * (rain ** 1.25) * duck)


def apply_guard(mix):
    """离线模拟 audio.js：DynamicsCompressor（阈值 −6/膝 6/2.5:1/8–220ms）→ 软限幅曲线。"""
    frame = int(SR * 0.01)
    nf = mix.shape[0] // frame
    env = np.sqrt(np.mean(mix[: nf * frame].reshape(nf, frame, 2) ** 2, axis=(1, 2)) + 1e-12)
    env_db = 20 * np.log10(env + 1e-12)
    t, knee, ratio = CONST["GUARD_THRESHOLD"], CONST["GUARD_KNEE"], CONST["GUARD_RATIO"]
    over = env_db - t
    gr = np.where(over <= -knee / 2, 0.0,
                  np.where(over >= knee / 2, over * (1 - 1 / ratio),
                           ((over + knee / 2) ** 2) / (2 * knee) * (1 - 1 / ratio)))
    atk = max(1, int(CONST["GUARD_ATTACK_MS"] / 1000 * SR / frame))
    rel = max(1, int(CONST["GUARD_RELEASE_MS"] / 1000 * SR / frame))
    sm = np.zeros_like(gr); prev = 0.0
    for i, g in enumerate(gr):
        prev += (g - prev) / (atk if g > prev else rel)
        sm[i] = prev
    gain = np.repeat(10 ** (-sm / 20.0), frame)
    out = mix.copy()
    out[: nf * frame] *= gain[:, None]
    K, C = CONST["GUARD_K"], CONST["GUARD_C"]
    span = C - K
    a = np.abs(out)
    y = np.where(a <= K, a, K + span * np.tanh((a - K) / span))
    return np.sign(out) * np.minimum(C, y)


def build_scenario(name, manifest, music, amb, rain=0.0, motor=False, one_shots=None,
                   duck_music=1.0, duck_amb=1.0, note="", p51_key=None, estimate=False):
    mix = np.zeros((N, 2))
    for k, w in music.items():
        mix += loop_to(asset_audio(k, manifest), N) * (w * duck_music * CONST["LAYER_X"] * CONST["MUS_BUS"] * CONST["MASTER"])
    for k, w in amb.items():
        mix += loop_to(asset_audio(k, manifest), N) * (w * duck_amb * CONST["AMB_BUS"] * CONST["MASTER"])
    if rain > 0.02:
        mix += synth_rain(rain, duck_amb) * CONST["AMB_BUS"] * CONST["MASTER"]
    if motor:
        m = asset_audio("motor", manifest)
        seg = m[int(18.0 * SR):int(21.965 * SR)]
        sample_t = 0.30 * 1.0 * (0.55 + 0.45 * 1.0) * (0.7 + 0.3 * 0.4)
        mix += loop_to(seg, N) * (sample_t * CONST["VEH_BUS"] * CONST["MASTER"])
    for k, bus, cue in (one_shots or []):
        x = asset_audio(k, manifest)
        bus_g = {"sfx": CONST["SFX_BUS"], "ui": CONST["UI_BUS"], "veh": CONST["VEH_BUS"], "amb": CONST["AMB_BUS"]}[bus]
        start = int(8.0 * SR); end = min(start + x.shape[0], N)
        mix[start:end] += x[:end - start] * (cue * bus_g * CONST["MASTER"])
    dry_tpk = 20 * np.log10(max(float(np.max(np.abs(mix))), 1e-9))
    out = apply_guard(mix)
    tmp = TMP / ("mix_%s.wav" % re.sub(r"[^\w\u4e00-\u9fff-]+", "_", name))
    write_wav(tmp, out)
    m = measure_wav(tmp)
    m.update({"scenario": name, "note": note, "estimate": estimate,
              "dry_sample_peak_dbfs": round(dry_tpk, 2),
              "guard_engaged": bool(dry_tpk > 20 * np.log10(CONST["GUARD_K"]))})
    ref = P51.get(p51_key) if p51_key else None
    m["p51"] = ref
    m["compliance_lufs"] = (m["lufs_i"] is not None and -26.0 <= m["lufs_i"] <= -22.0)
    m["compliance_peak"] = (m["tpk_dbfs"] is not None and m["tpk_dbfs"] <= -1.0)
    if ref and m["lufs_i"] is not None:
        m["delta_lufs_vs_p51"] = round(m["lufs_i"] - ref["lufs"], 2)
        m["delta_peak_vs_p51"] = round(m["tpk_dbfs"] - ref["peak"], 2)
    return m, out


MOOD_MUSIC = {
    "day": (0.70, 0.25, 0.35, 0.00, 0.10), "dusk": (0.70, 0.20, 0.20, 0.05, 0.25),
    "night": (0.65, 0.15, 0.10, 0.00, 0.40), "rain": (0.60, 0.10, 0.15, 0.10, 0.30),
}  # (main, lead, rhythm, tension, release) —— 与 audio.js MOOD_MUSIC 同步


def music_weights(section, phase="playing", active_event=False, paused=False, photo=False, mood=None):
    """镜像 audio.js musicWeights（2026-12-20 版：含 musicLead 动机轨与城市时段 MOOD_MUSIC）。"""
    duck = 0.28 if paused else (0.5 if photo else 1.0)
    base = {"S1": (0.72, 0.03, 0.10, 0.04, 0.24), "S2": (0.72, 0.06, 0.22, 0.02, 0.18),
            "S3": (0.68, 0.10, 0.34, 0.02, 0.14), "S4": (0.58, 0.04, 0.55, 0.08, 0.20),
            "S5": (0.50, 0.03, 0.09, 0.58, 0.24)}
    if phase == "menu":
        main, tension, rhythm, release, lead = 0.56, 0.0, 0.0, 0.12, 0.14
    elif phase == "result":
        main, tension, rhythm, release, lead = 0.22, 0.0, 0.0, 0.85, 0.30
    elif mood in MOOD_MUSIC:
        main, lead, rhythm, tension, release = MOOD_MUSIC[mood]
    else:
        main, tension, rhythm, release, lead = base.get(section, (0.68, 0.05, 0.16, 0.04, 0.20))
    if active_event and phase == "playing":
        tension = max(tension, 0.58); main *= 0.86; rhythm *= 0.85; lead *= 0.55
    return {"musicMain": main * duck, "musicTension": tension * duck, "musicRhythm": rhythm * duck,
            "musicRelease": release * duck, "musicLead": lead * duck}


def amb_weights(section, phase="playing", rain=0.0, paused=False, photo=False):
    """镜像 audio.js ambienceWeights（2026-12-20 版：HEAVY_RAIN_WEIGHT=0.70）。"""
    w = {}
    if phase in ("menu", "result"):
        w = {"bedCity": 0.48, "bedTraffic": 0.20, "bedAc": 0.10, "ambNightStreet": 0.55, "ambMainRoad": 0.25, "ambOffice": 0.10}
    elif section == "S1":
        w = {"bedCity": 0.46, "bedTraffic": 0.20, "bedAc": 0.42, "ambOffice": 0.72, "ambNightStreet": 0.22, "ambMainRoad": 0.16}
    elif section == "S2":
        w = {"bedCity": 0.46, "bedTraffic": 0.34, "bedAc": 0.10, "ambMainRoad": 0.70, "ambNightStreet": 0.36, "ambConstruction": 0.20, "ambOffice": 0.12}
    elif section == "S3":
        w = {"bedCity": 0.48, "bedTraffic": 0.36, "bedAc": 0.05, "ambMainRoad": 0.62, "ambBridge": 0.50, "ambConstruction": 0.32, "ambNightStreet": 0.34}
    elif section == "S4":
        w = {"bedCity": 0.44, "bedTraffic": 0.18, "bedAc": 0.12, "ambMarket": 1.0, "ambNightStreet": 0.30, "ambConstruction": 0.10}
    elif section == "S5":
        w = {"bedCity": 0.44, "bedTraffic": 0.16, "bedAc": 0.52, "ambVillage": 0.95, "ambNightStreet": 0.22, "ambConstruction": 0.08}
    if rain > 0.02:
        rw = CONST["HEAVY_RAIN_WEIGHT"] * (rain ** 1.1)
        if section == "S4" and phase == "playing":
            rw *= 0.62
        if section == "S1" and phase == "playing":
            rw *= 0.78
        w["ambHeavyRain"] = rw
        w["ambNightStreet"] = max(w.get("ambNightStreet", 0.0), 0.16 * rain)
        w["bedTraffic"] = w.get("bedTraffic", 0.0) * (1 - 0.35 * rain)
        if "ambMainRoad" in w:
            w["ambMainRoad"] *= (1 - 0.22 * rain)
    duck = 0.30 if paused else (0.55 if photo else 1.0)
    return {k: v * duck for k, v in w.items() if v * duck > 0}


def audit_mix(manifest):
    out = []
    for sec in ["S1", "S2", "S3", "S4", "S5"]:
        m, _ = build_scenario("%s-晴" % sec, manifest, music_weights(sec), amb_weights(sec), rain=0.0, motor=True,
                              note="%s 晴稳态骑行：配乐组 + 环境组 + 25km/h 电机质感层（离线干声）" % sec, p51_key=sec)
        out.append(m)
        m, _ = build_scenario("%s-暴雨" % sec, manifest, music_weights(sec), amb_weights(sec, rain=1.0), rain=1.0, motor=True,
                              note="%s 暴雨：重雨环境层（母带后）×0.70 + 雨噪 0.10·rain^1.25 + 电机（离线）" % sec, p51_key=sec)
        out.append(m)

    m, _ = build_scenario("事件张力-S3", manifest, music_weights("S3", active_event=True), amb_weights("S3"), motor=True,
                          one_shots=[("evR01Drone", "sfx", 0.68), ("evMegaphone", "sfx", 0.50)],
                          note="S3 触发事件：紧张层抬升 + R01 无人机/喊话叠加", p51_key="S3")
    out.append(m)
    m, _ = build_scenario("菜单-menu", manifest, music_weights("S1", phase="menu"), amb_weights("S1", phase="menu"),
                          note="主菜单背景（与 Windows P5.1 无对应项，仅观测）")
    out.append(m)
    m, _ = build_scenario("结算-result", manifest, music_weights("S1", phase="result"), amb_weights("S1", phase="result"),
                          note="结算页：release 层主导，环境菜单组，电机关")
    out.append(m)
    m, _ = build_scenario("暂停-paused", manifest, music_weights("S2", paused=True), amb_weights("S2", paused=True),
                          note="暂停：音乐 ×0.28，环境 ×0.30，电机门控关闭")
    out.append(m)
    m, _ = build_scenario("拍照-photo", manifest, music_weights("S2", photo=True), amb_weights("S2", photo=True),
                          one_shots=[("photoShutter", "ui", 0.90)], note="拍照模式：音乐 ×0.50，环境 ×0.55，快门")
    out.append(m)
    m, _ = build_scenario("极端叠加", manifest, music_weights("S3", active_event=True), amb_weights("S3"), motor=True,
                          one_shots=[("evR01Drone", "sfx", 0.68), ("evMegaphone", "sfx", 0.50),
                                     ("thunder1", "amb", CONST["THUNDER_CUE_GAIN"]), ("evCollision", "sfx", 0.85),
                                     ("evFall", "sfx", 0.85 * 0.72)],
                          note="S3 骑行 + 无人机/喊话 + 雷击(0.35) + 碰撞/摔倒，验总线余量", p51_key="extreme")
    out.append(m)

    # 城市线接入映射（city_main.js syncAudio）：day→S1 rain0 · dusk→S2 rain0 · night→S5 rain0 · rain→S4 rain0.95
    city_scenes = [
        ("city-day-S1", "S1", 0.0, False, "城市线 白天 · S1 园区段稳态（离线按 city_main.js 映射复现，mood=day 权重）", "day"),
        ("city-dusk-S2", "S2", 0.0, True, "城市线 黄昏 · S2 主干道段（路遇弹出→张力，mood=dusk 权重）", "dusk"),
        ("city-night-S5", "S5", 0.0, False, "城市线 入夜 · S5 村口段（mood=night 权重：抬 release 降节奏）", "night"),
        ("city-rain-S4", "S4", 0.95, False, "城市线 雨夜 · S4 骑楼段（mood=rain 权重 + rain 0.95 暴雨组×0.62 + 雨噪）", "rain"),
    ]
    for cname, sec, rain, ev, note, mood in city_scenes:
        m, _ = build_scenario(cname, manifest, music_weights(sec, active_event=ev, mood=mood), amb_weights(sec, rain=rain), rain=rain,
                              motor=True, note=note, estimate=True)
        out.append(m)

    # 断言：连续骑行状态 LUFS ∈ [−26,−22]（菜单/暂停/拍照属于非骑行状态，只观测不设硬门槛）
    riding_like = [s for s in out if s["scenario"].startswith(("S1-", "S2-", "S3-", "S4-", "S5-", "city-", "事件张力", "极端叠加", "结算"))]
    for s in riding_like:
        check("mix.lufs[-26,-22]:%s" % s["scenario"], s["compliance_lufs"], "I=%.1f" % s["lufs_i"])
    for s in out:
        check("mix.tpk<=-1:%s" % s["scenario"], s["compliance_peak"], "TPK=%.1f" % s["tpk_dbfs"])
    return out


# ---------------------------------------------------------------- 4) 路段机器盲听代理
WIN_LEN = 8.0
WIN_STARTS = [0.0, 5.0, 10.0, 15.0]  # 30 s 内 4 个 8 s 窗；两折交叉：{0,10}↔{5,15}


def window_features(mono, start_s):
    i0 = int(start_s * SR); i1 = min(mono.size, i0 + int(WIN_LEN * SR))
    x = mono[i0:i1]
    seg_len = 1 << 14
    hop = 1 << 13
    freqs = np.fft.rfftfreq(seg_len, 1.0 / SR)
    edges = np.geomspace(40.0, 12000.0, 19)
    band = np.zeros(18); cent = []; env = []; nf = 0
    for s in range(0, max(1, x.size - seg_len), hop):
        seg = x[s:s + seg_len] * np.hanning(seg_len)
        spec = np.abs(np.fft.rfft(seg)) ** 2
        tot = spec.sum() + 1e-18
        for b in range(18):
            band[b] += spec[(freqs >= edges[b]) & (freqs < edges[b + 1])].sum() / tot
        cent.append((spec * freqs).sum() / tot)
        env.append(np.sqrt(np.mean(x[s:s + 2400] ** 2) + 1e-15))
        nf += 1
    band = 10 * np.log10(band / max(nf, 1) + 1e-12)
    env_db = 20 * np.log10(np.asarray(env) + 1e-12)
    ec = env_db - env_db.mean()
    es = np.abs(np.fft.rfft(ec * np.hanning(ec.size))) ** 2 if ec.size > 4 else np.ones(4)
    ef = np.fft.rfftfreq(ec.size, 2400.0 / SR)
    mod = es[(ef >= 0.5) & (ef <= 8.0)].sum() / (es.sum() + 1e-18)
    return np.asarray(list(band) + [float(np.mean(cent)) / 1000.0, float(np.std(cent)) / 1000.0,
                                    float(np.std(env_db)), float(mod)])


def fingerprints(manifest):
    names = ["S1", "S2", "S3", "S4", "S5"]
    samples = []  # (section, start_s, feature)
    raws = []
    for sec in names:
        m, mix = build_scenario("盲听-%s" % sec, manifest, music_weights(sec), amb_weights(sec), motor=True,
                                note="路段盲听指纹 %s" % sec)
        mono = mix.mean(axis=1)
        for st in WIN_STARTS:
            samples.append((sec, st, window_features(mono, st)))
        whole = window_features(mono, 0.0)
        raws.append({"section": sec, "lufs_i": m["lufs_i"], "tpk_dbfs": m["tpk_dbfs"],
                     "band_db": [round(float(v), 2) for v in whole[:18]],
                     "centroid_mean_hz": round(float(whole[18]) * 1000, 1), "centroid_std_hz": round(float(whole[19]) * 1000, 1),
                     "env_std_db": round(float(whole[20]), 2), "mod_ratio_0p5_8hz": round(float(whole[21]), 3)})
    F = np.asarray([s[2] for s in samples])
    Z = (F - F.mean(axis=0)) / (F.std(axis=0) + 1e-9)
    Z = Z / (np.linalg.norm(Z, axis=1, keepdims=True) + 1e-9)
    correct = 0; total = 0; pairs = []
    for fold in (0, 1):
        train_starts = {0.0, 10.0} if fold == 0 else {5.0, 15.0}
        test_starts = {5.0, 15.0} if fold == 0 else {0.0, 10.0}
        centroids = {}
        for sec in names:
            idx = [i for i, s in enumerate(samples) if s[0] == sec and s[1] in train_starts]
            cvec = Z[idx].mean(axis=0)
            centroids[sec] = cvec / (np.linalg.norm(cvec) + 1e-9)
        for i, s in enumerate(samples):
            if s[1] not in test_starts:
                continue
            scores = {sec: float(Z[i] @ c) for sec, c in centroids.items()}
            pred = max(scores, key=scores.get)
            pairs.append((s[0], pred)); total += 1
            if pred == s[0]:
                correct += 1
    acc = correct / max(1, total)
    check("blind.machine_proxy_acc>=0.60", acc >= 0.60, "acc=%.2f (%d/%d) pairs=%s" % (acc, correct, total, pairs))
    # 路段两两声学距离（频带能量平均差，dB）
    dist = {}
    for i in range(len(names)):
        for j in range(i + 1, len(names)):
            dist["%s-%s" % (names[i], names[j])] = round(float(np.mean(np.abs(np.asarray(raws[i]["band_db"]) - np.asarray(raws[j]["band_db"])))), 2)
    return {"method": "机器代理（非人耳试听）：8 s 窗 18 频带能量 + 频谱质心均值/标准差 + 包络标准差/调制占比；两折交叉（训练窗 0/10 s ↔ 测试窗 5/15 s），最近质心余弦分类；随机基线 20%",
            "sections": names, "accuracy": round(acc, 3), "tests": total, "correct": correct,
            "confusion_pairs": [{"true": a, "pred": b} for a, b in pairs],
            "band_mean_abs_diff_db": dist, "fingerprints": raws}


def main():
    manifest = json.loads(MANIFEST_PATH.read_text(encoding="utf-8"))
    print("[audio-analysis] assets =", len(manifest["files"]), " constants =", {k: v for k, v in CONST.items() if k != "VOICE_CAPS"})
    assets = audit_assets(manifest)
    events = audit_event_coverage(manifest)
    mixes = audit_mix(manifest)
    blind = fingerprints(manifest)

    failed = [c for c in CHECKS if not c["ok"]]
    payload = {
        "schemaVersion": 1, "generatedBy": "tools/audio/analyze_web_audio.py", "round": "Web声音补强-20261220",
        "prd": "PRD 10.5（2026-12-19 听感返工）：连续骑行整体 −24 LUFS ±2，事件峰值 ≤ −1 dBFS",
        "note": "离线干声模型：按 audio.js 常量/权重/压缩器/软限幅复现；不含卷积混响湿声与电机合成振荡器（电机仅含样本质感层），真实浏览器值以 web/checks/audio-review.cjs 运行态为准；未做人耳试听",
        "runtimeConstants": CONST, "summary": {"assets": len(assets), "events": events["total_events"], "mapped": events["mapped_events"],
                                                 "checks": len(CHECKS), "failed": len(failed), "blind_proxy_accuracy": blind["accuracy"]},
        "checks": CHECKS, "assets": assets, "events": events, "mixes": mixes, "blindListeningProxy": blind,
    }
    (EVID / "audio-analysis.json").write_text(json.dumps(payload, ensure_ascii=False, indent=2) + "\n", encoding="utf-8", newline="\n")
    cols = ["scenario", "lufs_i", "lufs_m_max", "tpk_dbfs", "lra", "dry_sample_peak_dbfs", "guard_engaged",
            "compliance_lufs", "compliance_peak", "delta_lufs_vs_p51", "estimate", "note"]
    with open(EVID / "mix_report.csv", "w", encoding="utf-8", newline="") as f:
        w = csv.writer(f, lineterminator="\n")
        w.writerow(cols)
        for s in mixes:
            w.writerow([s.get(c, "") for c in cols])
    print("\n== 资产 %d 项 / 事件 %d 个（映射 %d） / 检查 %d 项（失败 %d）==" % (len(assets), events["total_events"], events["mapped_events"], len(CHECKS), len(failed)))
    print("\n== 混音测量（离线等效，LUFS / TPK dBFS）==")
    for s in mixes:
        print("  %-14s I=%6.1f  Mmax=%6.1f  TPK=%6.1f  LUFSok=%-5s PEAKok=%-5s %s" % (
            s["scenario"], s["lufs_i"], s["lufs_m_max"], s["tpk_dbfs"], s["compliance_lufs"], s["compliance_peak"],
            ("ΔP5.1=%+.1f" % s["delta_lufs_vs_p51"]) if "delta_lufs_vs_p51" in s else ""))
    print("\n== 路段盲听（机器代理）acc=%.2f (%d/%d) 错分=%s ==" % (
        blind["accuracy"], blind["correct"], blind["tests"],
        [p for p in blind["confusion_pairs"] if p["true"] != p["pred"]]))
    if failed:
        print("\nFAILED (%d):" % len(failed))
        for c in failed[:40]:
            print("  - %s  %s" % (c["name"], c["detail"]))
    print("[audio-analysis] -> %s" % (EVID / "audio-analysis.json"))
    return 0 if not failed else 1


if __name__ == "__main__":
    sys.exit(main())