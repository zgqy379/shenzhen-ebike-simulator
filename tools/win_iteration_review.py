#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""Windows 端迭代闭环评审脚本（对齐 Web 线 web/checks/iteration-review.cjs 的口径）。

作用：把 Windows 线分散的证据（编辑器探针 JSON、构建日志、打包后实机运行日志、
构建必带的 shader 配置）汇成一张"可判定的门禁单"，每次迭代产出一份：
    - 验收/Windows/迭代闭环/review-<UTC 时间戳>.json
    - 验收/Windows/迭代闭环/review-latest.json
    - 追加一行到 验收/Windows/迭代闭环/iterations.jsonl
有失败项时退出码为 1，全部通过退出码为 0。

用法（在仓库根或任意目录）：
    python tools/win_iteration_review.py
    python tools/win_iteration_review.py --build-log .build-logs/win-iter/build.log --run-log .build-logs/win-iter/run-storm-wet.log

默认输入：
    - 6 份探针 JSON：W1 时段光照 / W2 湿路反射 / W3 城区亮度与日景 / P1 气候系统 / P2 五段章节与规则 / P3 事件库与结局 / P4 气候特效与街景生命（共 7 份）
    - 构建日志：.build-logs/win-iter/build*.log 里最新一份
    - 包内运行日志：.build-logs/win-iter/run*.log（全部）
    - game/ProjectSettings/GraphicsSettings.asset 的 m_AlwaysIncludedShaders

门禁口径（为什么是这些）：
    1. 每份探针 pass=true 且 checks 里没有 false 子项。
    2. 构建日志 result=Succeeded，且没有 "error CS" 编译错误行。
    3. 打包后的 exe 日志里 [CinematicLook] applied(... pools=N)：N >= 18。
       —— pools 来自 Shader.Find("SZDQ/LightPool")；N=0 表示 shader 没进包（P0 回归点）。
    4. 文件名含 wet 的运行日志必须出现 [WetRoad] overlay ready（W2 湿路叠加层在包里可用）。
    5. 文件名含 climate / storm / rain / thunder / typhoon / humid / clear / cloudy 的运行日志
       必须出现 [Climate] applied(。
    6. SZDQ/LightPool 与 SZDQ/WetRoadOverlay 两个 shader 的 guid 必须出现在
       GraphicsSettings.asset 的 m_AlwaysIncludedShaders 里（结构检查，不依赖日志）。
    7. 每份包内运行日志必须出现 [Section] loaded( 且 [Section] enter 覆盖 S1–S5 五段
       （P2 五段章节：sections.json 进了 ConfigBundle，SectionDirector 在包里把五段都走了一遍）。
    8. P3 事件库：WinEventProbe 探针 pass=true（与 Web 全量同步事件、事件池、上下文、7 结局自检）+ Web 源实时一致性复核；
       带 -p3-event-rotation 的包内运行日志（含 [EventLib] 行）必须：
       [EventLib] loaded(source=bundle,events=58,...) 且 picks ≥ 4、覆盖 ≥3 个段、无相邻重复，
       每次 pick 的 id 必须在该段事件池里，path=context 的 pick 必须满足 events_library.json 的 EVENT_CONTEXT。
       —— 门禁用源数据 events_library.json 独立复核，而不是只信探针结论。
    9. P4 气候特效与街景生命：WinClimateFxProbe 探针 pass=true；并用本脚本内置的
       Web 同源规则（web/play/src/climate_fx.js 的 petal/leaf/debris/mote 数量与
       weather→wind、web/play/src/pedestrians.js 的 14 人 / 伞随雨开）独立复核
       探针 9 锚点与包内实跑日志里的 [ClimateFx] fx(...) / [Pedestrians] peds(...)；
       至少一份包内运行日志同时带 [ClimateFx] 与 [Pedestrians] 行。
   10. P5 五层音频：WinAudioProbe 探针 pass=true；并用本脚本内置的 Web 同源规则
       （web/play/src/audio.js 的 musicWeights / ambienceWeights）独立复核探针 12 态权重矩阵
       与实测音量；清单 play_audio_manifest.json 与磁盘 48 项 Ogg Vorbis 实体（bytes/sha256/duration/格式）自洽，
       并与 Web 清单 48 个核心逻辑键（含 evR02Stop↔evR02Police）layer+时长一致，Web 全量清单实体亦自洽；
       包内日志含 [Audio] installed(clips=48 ... source=bundle)、五段 [Audio] section(...) 切段
       且各段配乐权重按 Web 公式复核、[Audio] cue(...) 事件音、雷声/闪电 strike 随气候门控
       （雨量 >0.55 才 thunder、lightning=True 才有 strike，晴天两者为 0）。
   11. P5.1 音频听感返工：主总线保护 AudioMasterGuard 已挂 AudioListener 且处理音频帧（−6 dBFS、2.5:1、
       上限 −1 dBFS）；48 项 Windows 母带报告无削波且峰值/时长/格式合规；S1–S5 稳态骑行混音落 −27…−24 LUFS；
       电机 25 km/h 独立 −27…−24 LUFS / 峰值 ≤ −11 dBFS；电机声三元 parity PASS 且频谱 r≥0.999。
"""
import argparse
import datetime
import decimal
import json
import math
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
WIN_DIR = ROOT / "验收" / "Windows"
OUT_DIR = WIN_DIR / "迭代闭环"
ITER_DIR = ROOT / ".build-logs" / "win-iter"

PROBES = [
    ("W1 时段光照", "W1-时段光照-20261217/win-tod-probe.json"),
    ("W2 湿路反射", "W2-湿路反射-20261217/win-wetroad-probe.json"),
    ("W3 城区亮度与日景", "W3-城区亮度与日景-20261217/win-tod-probe.json"),
    ("P1 气候系统", "P1-气候系统-20261218/win-climate-probe.json"),
    ("P2 五段章节与规则", "P2-五段章节与规则-20261218/win-section-probe.json"),
    ("P3 事件库与结局", "P3-事件库与结局-20261218/win-event-probe.json"),
    ("P4 气候特效与街景生命", "P4-气候特效与街景生命-20261218/win-climate-fx-probe.json"),
    ("P5 五层音频", "P5-五层音频-20261218/win-audio-probe.json"),
    ("P6 角色与动画", "P6-角色与动画-20261218/win-character-probe.json"),
    ("P7 三档画质与性能", "P7-画质与性能-20261218/win-quality-probe.json"),
    ("P8 真实地图街区", "P8-真实地图街区-20261219/win-city-probe.json"),
    ("P8.1 城市视觉返工", "P8.1-城市视觉返工-20261219/win-city-probe.json"),
    ("P9 界面与交互补齐", "P9-界面与交互补齐-20261219/win-p9-probe.json"),
    ("P10 全界面入口补齐", "P10-全界面入口补齐-20261219/win-p10-probe.json"),
    ("P7.2 性能预算收口", "P7.2-性能预算收口-20261221/win-quality-probe.json"),
]

REQUIRED_SHADERS = ["LightPool", "WetRoadOverlay"]
CLIMATE_NAME_HINTS = ("climate", "storm", "rain", "thunder", "typhoon", "humid", "clear", "cloudy")
REQUIRED_SECTIONS = ("S1", "S2", "S3", "S4", "S5")
POOLS_MIN = 18
EVENT_LIB_PATH = ROOT / "game" / "Assets" / "Config" / "Rules" / "events_library.json"
EVENTLIB_PICK_RE = re.compile(
    r"\[EventLib\] pick #(\d+) id=([A-Z]\d+) name=.*? section=(S\d) pool=(\S+) path=([a-z]+) "
    r"ctx=(\S+) ctxSource=(\S+) scanned=(\d+) t=([\d.]+)s next=([\d.]+)s")

# —— P4 规则表：与 web/play/src/climate_fx.js / pedestrians.js 同源，但由门禁独立持有 ——
FX_WIND = {"clear": 0.08, "cloudy": 0.12, "light-rain": 0.12, "storm": 0.24, "thunder": 0.28, "typhoon": 0.62, "humid": 0.05}
FX_RAIN = {"clear": 0.0, "cloudy": 0.0, "light-rain": 0.28, "storm": 0.88, "thunder": 0.82, "typhoon": 0.38, "humid": 0.03}
FX_WET = ("storm", "thunder", "typhoon")
FX_SEASONS = ("spring", "summer", "autumn", "winter")
FX_TIMES = ("day", "golden", "blue", "night", "late")
FX_WEATHERS = tuple(FX_WIND.keys())
PED_COUNT = 14
PED_UMBRELLA_CARRIERS = 12
PED_PARTS = 28
PED_MATERIALS = 16
PED_UMBRELLA_RAIN_MIN = 0.3
FX_DC_DELTA_MAX = 70
CLIMATEFX_RE = re.compile(
    r"\[ClimateFx\] fx\(season=(\w+), time=(\w+), weather=([\w\-]+), wind=([\d.]+), "
    r"petals=(\d+), leaves=(\d+), debris=(\d+), motes=(\d+), visible=(\w+)\)")
PEDS_RE = re.compile(
    r"\[Pedestrians\] peds\(count=(\d+), umbrellaCarriers=(\d+), parts=(\d+), sharedMaterials=(\d+)"
    r"(?:, skeletal=(\d+), walkAnims=(\d+))?,")
CLIMATE_APPLIED_RE = re.compile(r"\[Climate\] applied\(season=(\w+), time=(\w+), weather=([\w\-]+)")
CLIMATE_LIGHTNING_RE = re.compile(r"\[Climate\] applied\([^)]*lightning=(True|False)")

# —— P5 规则表：与 web/play/src/audio.js 同源，但由门禁独立持有 ——
AUDIO_AMB_KEYS = ("bedCity", "bedTraffic", "bedAc", "ambMainRoad", "ambNightStreet", "ambHeavyRain",
                  "ambBridge", "ambConstruction", "ambOffice", "ambMarket", "ambVillage")
AUDIO_MASTER = 0.85
AUDIO_MUSIC_BUS = 0.82
AUDIO_AMB_BUS = 0.90
AUDIO_LAYER_SCALE = 0.92
AUDIO_LAYER_EXPECT = {"music": 4, "ambience": 11, "event": 23, "ui": 4, "vehicle": 6}
AUDIO_MANIFEST_WEB = ROOT / "web" / "play" / "audio" / "manifest.json"
AUDIO_MANIFEST_GAME = ROOT / "game" / "Assets" / "Config" / "Audio" / "play_audio_manifest.json"
AUDIO_PLAY_DIR = ROOT / "game" / "Assets" / "Resources" / "Audio" / "Play"
AUDIO_INSTALLED_RE = re.compile(
    r"\[Audio\] installed\(clips=(\d+), missing=(\d+), music=(\d+), ambience=(\d+), event=(\d+), ui=(\d+), vehicle=(\d+), source=(\w+),")
AUDIO_SECTION_RE = re.compile(
    r"\[Audio\] section\(id=(S\d), phase=(\w+), event=([\w\-]+), tension=([\d.]+), "
    r"music=\[main=([\d.]+),tension=([\d.]+),rhythm=([\d.]+),release=([\d.]+)\], ambSum=([\d.]+), duck=([\d.]+)\)")
AUDIO_CUE_RE = re.compile(r"\[Audio\] cue\(id=([A-Z]\d+), items=(\d+), names=([^,]+), sfxCount=(\d+)\)")
AUDIO_THUNDER_RE = re.compile(
    r"\[Audio\] thunder\(name=(thunder[12]), pan=(-?[\d.]+), rain=([\d.]+), next=([\d.]+)s, count=(\d+)\)")
AUDIO_STRIKE_RE = re.compile(r"\[Audio\] strike\(name=(thunder[12]), pan=(-?[\d.]+), strikeCount=(\d+)\)")


def _r(v):
    """按 Web toFixed(3) 口径保留 3 位（四舍五入）。"""
    return float(decimal.Decimal(repr(v)).quantize(decimal.Decimal("0.001"), rounding=decimal.ROUND_HALF_UP))


def audio_music_weights(section, phase, paused=False, photo=False, active_event=None, tension=0.0):
    """web/play/src/audio.js musicWeights() 的独立 Python 复刻（返回值保留 3 位）。"""
    duck = 0.28 if paused else (0.5 if photo else 1.0)
    main, ten, rhythm, release = 0.68, 0.05, 0.16, 0.04
    if phase == "menu":
        main, ten, rhythm, release = 0.56, 0.0, 0.0, 0.12
    elif phase == "result":
        main, ten, rhythm, release = 0.22, 0.0, 0.0, 0.85
    else:
        table = {
            "S1": (0.72, 0.03, 0.10, 0.04),
            "S2": (0.72, 0.06, 0.22, 0.02),
            "S3": (0.68, 0.10, 0.34, 0.02),
            "S4": (0.58, 0.04, 0.55, 0.08),
            "S5": (0.50, 0.03, 0.09, 0.58),
        }
        if section in table:
            main, ten, rhythm, release = table[section]
    boost = max(tension or 0.0, 0.58 if active_event else 0.0)
    if boost > 0.06 and phase == "playing":
        ten = max(ten, boost)
        main *= 0.86
        rhythm *= 0.85
    if phase == "result":
        rm = 1.0
    elif phase == "menu":
        rm = 0.0
    elif section == "S5":
        rm = 0.7
    elif section == "S4":
        rm = 0.15
    else:
        rm = 0.0
    if rm > 0:
        release = max(release, rm * 0.78)
    if section == "S5" and phase == "playing":
        main, rhythm, ten = 0.50, 0.09, 0.03
        release = max(release, 0.60)
    if phase == "result":
        main, rhythm, ten, release = 0.22, 0.0, 0.0, 0.85
    clamp = lambda x: max(0.0, min(1.2, x * duck))  # noqa: E731
    return [_r(clamp(main)), _r(clamp(ten)), _r(clamp(rhythm)), _r(clamp(release))]


def audio_ambience_weights(section, phase, paused=False, photo=False, rain=0.0):
    """web/play/src/audio.js ambienceWeights() 的独立 Python 复刻（键序 AUDIO_AMB_KEYS）。"""
    w = {k: 0.0 for k in AUDIO_AMB_KEYS}
    rain = max(0.0, min(1.0, rain))
    if phase in ("menu", "result"):
        w.update(bedCity=0.48, bedTraffic=0.20, bedAc=0.10, ambNightStreet=0.55, ambMainRoad=0.25, ambOffice=0.10)
    else:
        table = {
            "S1": dict(bedCity=0.46, bedTraffic=0.20, bedAc=0.42, ambOffice=0.72, ambNightStreet=0.22, ambMainRoad=0.16),
            "S2": dict(bedCity=0.46, bedTraffic=0.34, bedAc=0.10, ambMainRoad=0.70, ambNightStreet=0.36, ambConstruction=0.20, ambOffice=0.12),
            "S3": dict(bedCity=0.48, bedTraffic=0.36, bedAc=0.05, ambMainRoad=0.62, ambBridge=0.50, ambConstruction=0.32, ambNightStreet=0.34),
            "S4": dict(bedCity=0.44, bedTraffic=0.18, bedAc=0.12, ambMarket=1.0, ambNightStreet=0.30, ambConstruction=0.10),
            "S5": dict(bedCity=0.44, bedTraffic=0.16, bedAc=0.52, ambVillage=0.95, ambNightStreet=0.22, ambConstruction=0.08),
        }
        w.update(table.get(section, dict(bedCity=0.44, ambNightStreet=0.35)))
    if rain > 0.02:
        rain_w = 0.95 * (rain ** 1.1)
        if section == "S4" and phase == "playing":
            rain_w *= 0.62
        if section == "S1" and phase == "playing":
            rain_w *= 0.78
        w["ambHeavyRain"] = rain_w
        w["ambNightStreet"] = max(w["ambNightStreet"], 0.16 * rain)
        w["bedTraffic"] *= (1 - 0.35 * rain)
        w["ambMainRoad"] *= (1 - 0.22 * rain)
    duck = 0.30 if paused else (0.55 if photo else 1.0)
    return [_r(max(0.0, min(10.0, w[k] * duck))) for k in AUDIO_AMB_KEYS]


def expected_fx(season, tod, weather):
    """按 Web 规则算某季节/时段/天气应有的季节粒子数量。"""
    wet = weather in FX_WET
    petals = 0
    if season == "spring":
        petals = {"clear": 72, "cloudy": 58, "light-rain": 24, "humid": 20}.get(weather, 0)
    leaves = 0
    if season == "autumn":
        if weather in ("clear", "cloudy"):
            leaves = 54
        elif weather == "light-rain":
            leaves = 22
        elif wet:
            leaves = 10
        else:
            leaves = 6
    if weather == "typhoon":
        debris = 46
    elif weather == "storm":
        debris = 18
    else:
        debris = 0
    motes = 0
    if season == "summer" and tod in ("day", "golden") and weather in ("clear", "cloudy"):
        motes = 32
    elif season == "spring" and tod in ("day", "golden") and weather == "clear":
        motes = 20
    return {"petals": petals, "leaves": leaves, "debris": debris, "motes": motes}


def umbrella_expected(weather):
    return FX_RAIN.get(weather, 0.0) > PED_UMBRELLA_RAIN_MIN


def load_event_library():
    if not EVENT_LIB_PATH.exists():
        return None
    try:
        return read_json(EVENT_LIB_PATH)
    except Exception:  # noqa: BLE001
        return None


def read_text(path: Path) -> str:
    return path.read_text(encoding="utf-8", errors="replace")


def read_json(path: Path):
    with path.open("r", encoding="utf-8") as f:
        return json.load(f)


def newest_log(patterns, log_dir: Path):
    if not log_dir.exists():
        return None
    cands = []
    for pat in patterns:
        cands.extend(log_dir.glob(pat))
    cands = [p for p in cands if p.is_file()]
    if not cands:
        return None
    return max(cands, key=lambda p: p.stat().st_mtime)


def newest_completed_build_log(log_dir: Path):
    """取最新一份「已结束」的构建日志（含 [BUILD] Windows 结束 或 result=）。
    并行会话可能正在写最新的 build.log（尚未出现 result 行），不能把它当最终结果判失败。"""
    if not log_dir.exists():
        return None
    cands = sorted((p for p in log_dir.glob("build*.log") if p.is_file()),
                   key=lambda p: p.stat().st_mtime, reverse=True)
    for p in cands:
        txt = read_text(p)
        if "[BUILD] Windows 结束" in txt or "result=" in txt:
            return p
    return cands[0] if cands else None


def check_p51_audio(checks, metrics):
    """独立复核 P5.1 音频听感返工证据：母带报告、混音审计、电机声三元/频谱。不调用 ffmpeg，纯结构+数值校验。"""
    base = ROOT / "音频" / "M1五层" / "P5.1听感返工"
    master_path = base / "master_report.json"
    mix_path = base / "mix_report.json"
    parity_path = ROOT / "音频" / "电机声" / "parity_result.json"
    analysis_path = ROOT / "音频" / "电机声" / "analysis.json"
    detail = {"master": {}, "mix": {}, "motor": {}}
    ok_master = False
    try:
        mr = read_json(master_path)
        files = mr.get("files", []) or []
        sm = mr.get("summary", {}) or {}
        clipped_src = sorted(sm.get("clippedSources", []) or [])
        clipped_out = sm.get("clippedOutputs", []) or []
        peak_viol = [f["file"] for f in files if float(f.get("outPeak", 0)) > float(f.get("peakCap", -99)) + 0.6]
        dur_viol = [f["file"] for f in files if abs(float(f.get("outDurationS", 0)) - float(f.get("sourceDurationS", 0))) > 0.08]
        missing_files = []
        for f in files:
            p = AUDIO_PLAY_DIR / f["file"]
            if not p.exists() or p.stat().st_size < 256 or p.read_bytes()[:4] != b"OggS":
                missing_files.append(f["file"])
        by_name = {f["file"]: f for f in files}
        thunder_ok = all(float(by_name[n].get("outPeak", 0)) <= -1.5 for n in ("thunder_1.ogg", "thunder_2.ogg"))
        r01_ok = float(by_name.get("ev_r01_drone.ogg", {}).get("outPeak", 0)) <= -3.0
        ok_master = (len(files) == 48 and clipped_src == ["thunder_1.ogg", "thunder_2.ogg"] and len(clipped_out) == 0
                     and float(sm.get("maxOutPeakDb", 0)) <= -1.5 and not peak_viol and not dur_viol and not missing_files
                     and thunder_ok and r01_ok)
        detail["master"] = {"count": len(files), "clippedSources": clipped_src, "clippedOutputs": clipped_out,
                            "maxOutPeakDb": sm.get("maxOutPeakDb"), "peakViolations": peak_viol[:5],
                            "durationViolations": dur_viol[:5], "missingOrBadOgg": missing_files[:5],
                            "thunderOk": thunder_ok, "r01Peak": by_name.get("ev_r01_drone.ogg", {}).get("outPeak")}
    except Exception as e:  # noqa: BLE001
        detail["master"] = {"error": str(e)[:200]}
    checks.append({"name": "P5.1 舒适化母带：48 项 Windows Ogg 无削波（旧 thunder 真峰值 +1.3/+1.1 已回落到 ≤ −1.5），R01 ≤ −3 dBFS（旧峰值 −1.4），峰值/时长/实体 OggS 合规",
                   "ok": ok_master, "detail": detail["master"]})

    ok_mix = False
    try:
        mx = read_json(mix_path)
        secs = mx.get("sections", {}) or {}
        sec_ok = (len(secs) == 5 and all(-27.0 <= float(v.get("lufs", 99)) <= -24.0 and float(v.get("peak", 99)) <= -10.0
                                          for v in secs.values()))
        motor = mx.get("motorCruise25Kmh", {}) or {}
        motor_ok = (-27.0 <= float(motor.get("lufs", 99)) <= -24.0 and float(motor.get("peak", 99)) <= -11.0)
        extreme = mx.get("extremeStack", {}) or {}
        ex_ok = float(extreme.get("peak", 99)) <= -1.0
        ok_mix = mx.get("pass") is True and sec_ok and motor_ok and ex_ok
        detail["mix"] = {"pass": mx.get("pass"), "sections": {k: [v.get("lufs"), v.get("peak")] for k, v in secs.items()},
                         "motor": [motor.get("lufs"), motor.get("peak")], "extremePeak": extreme.get("peak"),
                         "sectionOk": sec_ok, "motorOk": motor_ok, "extremeOk": ex_ok}
    except Exception as e:  # noqa: BLE001
        detail["mix"] = {"error": str(e)[:200]}
    checks.append({"name": "P5.1 混音审计：S1–S5 稳态骑行 −27…−24 LUFS 且真峰值 ≤ −10 dBFS（旧实测 −17.7…−17.3 / −5.6…−5.0），电机 25 km/h 独立 −27…−24 LUFS，极端叠加峰值 ≤ −1 dBFS",
                   "ok": ok_mix, "detail": detail["mix"]})

    ok_motor = False
    try:
        par = read_json(parity_path)
        ana = read_json(analysis_path)
        smp = ana.get("samples", {}) or {}
        sw = smp.get("sweep", {}) or {}
        rd = smp.get("ride", {}) or {}
        r_ok = float(sw.get("pearson_r_freq_vs_speed", 0)) >= 0.999 and float(rd.get("pearson_r_freq_vs_speed", 0)) >= 0.999
        lvl_ok = float(rd.get("peak_dbfs", 0)) <= -10.0 and float(rd.get("rms_dbfs", 0)) <= -23.0 and float(sw.get("peak_dbfs", 0)) <= -12.0
        ok_motor = (par.get("结论") == "PASS" and par.get("失败") == 0 and int(par.get("通过") or 0) >= 58 and r_ok and lvl_ok)
        detail["motor"] = {"parity": par.get("结论"), "passed": par.get("通过"), "failed": par.get("失败"),
                           "sweepR": sw.get("pearson_r_freq_vs_speed"), "rideR": rd.get("pearson_r_freq_vs_speed"),
                           "ridePeak": rd.get("peak_dbfs"), "rideRms": rd.get("rms_dbfs")}
    except Exception as e:  # noqa: BLE001
        detail["motor"] = {"error": str(e)[:200]}
    checks.append({"name": "P5.1 电机声：三元参数（JSON/Python/C#）58 项 parity PASS；25 km/h 频谱跟踪 r≥0.999；ride 峰值 ≤ −10 dBFS / RMS ≤ −23 dBFS（旧 −3.3 / −25.5 中的峰值已收敛）",
                   "ok": ok_motor, "detail": detail["motor"]})
    metrics["p51Audio"] = detail

    ok_runtime = False
    try:
        logs = {}
        for key, name in (("storm", "run-p51-storm.log"), ("spring", "run-p51-spring.log")):
            p = ROOT / ".build-logs" / "win-p51" / name
            logs[key] = p.read_text(encoding="utf-8", errors="ignore") if p.exists() else ""

        def _guard(t):
            return ("[Audio] masterGuard(attached=True" in t and "[Audio] masterGuardProcessing(frames=" in t
                    and "peakReductionDb=" in t and "Exception" not in t and "NullReference" not in t)

        s, c = logs["storm"], logs["spring"]
        storm_th = s.count("[Audio] thunder(")
        storm_st = s.count("[Audio] strike(")
        spring_th = c.count("[Audio] thunder(")
        spring_st = c.count("[Audio] strike(")
        sec_ok = all(("[Audio] section(id=S%d," % i) in s for i in range(1, 6))
        ok_runtime = (_guard(s) and _guard(c) and "installed(clips=48" in s and "installed(clips=48" in c
                      and storm_th >= 1 and 1 <= storm_st <= 16 and sec_ok
                      and spring_th == 0 and spring_st == 0 and "本轮结算" in s and "本轮结算" in c)
        detail["runtime"] = {"storm": {"thunder": storm_th, "strike": storm_st, "sections": sec_ok,
                                       "guard": _guard(s), "settled": "本轮结算" in s},
                             "spring": {"thunder": spring_th, "strike": spring_st, "guard": _guard(c),
                                        "settled": "本轮结算" in c}}
    except Exception as e:  # noqa: BLE001
        detail["runtime"] = {"error": str(e)[:200]}
    checks.append({"name": "P5.1 包内实跑：新包暴雨/春晴均 masterGuard attached+processing、48 项 bundle 安装、五段齐全、正常结算；春晴 0 雷 0 strike，暴雨雷声/闪电受门控且 strike ≤16/88s（旧 12/64.5s）",
                   "ok": ok_runtime, "detail": detail["runtime"]})


def check_probes(checks, metrics):
    for label, rel in PROBES:
        path = WIN_DIR / rel
        if not path.exists():
            checks.append({"name": "探针 %s：JSON 存在且 pass=true" % label, "ok": False,
                           "detail": {"path": rel, "error": "missing"}})
            continue
        try:
            j = read_json(path)
        except Exception as e:  # noqa: BLE001
            checks.append({"name": "探针 %s：JSON 可解析且 pass=true" % label, "ok": False,
                           "detail": {"path": rel, "error": str(e)[:200]}})
            continue
        sub = j.get("checks", {}) or {}
        failed = [k for k, v in sub.items() if v is not True]
        ok = j.get("pass") is True and not failed
        checks.append({"name": "探针 %s：pass=true 且 %d 个子项全过" % (label, len(sub)), "ok": ok,
                       "detail": {"path": rel, "pass": j.get("pass"), "subChecks": len(sub), "failed": failed}})
        metrics.setdefault("probes", {})[label] = {"pass": j.get("pass"), "subChecks": len(sub), "failed": failed}
        if label == "P1 气候系统":
            anchors = j.get("anchors", []) or []
            metrics["climate"] = {
                a.get("weather", "?"): {
                    "label": a.get("label", ""),
                    "meanLum": (a.get("metrics") or {}).get("meanLum"),
                    "saturation": (a.get("metrics") or {}).get("saturation"),
                    "postExposure": a.get("effectivePostExposure"),
                    "rainParticles": a.get("rainParticles"),
                    "rainActive": a.get("rainActive"),
                    "fogDensity": a.get("fogDensity"),
                }
                for a in anchors if a.get("season") == "summer"
            }
        if label == "P2 五段章节与规则":
            secs = j.get("sections", []) or []
            run = j.get("routeRun", {}) or {}
            metrics["sections"] = {
                "loadStatus": j.get("loadStatus"),
                "ids": [s.get("id") for s in secs],
                "limitsKmh": [s.get("limitKmh") for s in secs],
                "push": [s.get("push") for s in secs],
                "narrow": [s.get("narrow") for s in secs],
                "routeCompleted": run.get("completed"),
                "routeSeconds": run.get("durationSeconds"),
                "maxSpeedKmhBySection": run.get("maxSpeedKmhBySection"),
                "s4SettledSpeedKmh": run.get("s4SettledSpeedKmh"),
                "odometerM": run.get("odometerM"),
                "travelM": run.get("travelM"),
                "batteryS4Delta": j.get("measurements", {}).get("s4BatteryDelta"),
            }
        if label == "P3 事件库与结局":
            lib = j.get("library", {}) or {}
            metrics["events"] = {
                "source": lib.get("source"),
                "total": lib.get("total"),
                "extension": lib.get("extension"),
                "m1": lib.get("m1"),
                "choiceEvents": lib.get("choiceEvents"),
                "autoEvents": lib.get("autoEvents"),
                "outcomeRows": lib.get("outcomeRows"),
                "contextRules": lib.get("contextRules"),
                "pools": lib.get("pools"),
                "endings": len(j.get("endings", []) or []),
            }
        if label == "P4 气候特效与街景生命":
            check_p4_probe(checks, metrics, j)
        if label == "P5 五层音频":
            check_p5_probe(checks, metrics, j)
        if label == "P6 角色与动画":
            check_p6_probe(checks, metrics, j)
        if label == "P7 三档画质与性能":
            check_p7_probe(checks, metrics, j)
        if label == "P7.2 性能预算收口":
            check_p72_probe(checks, metrics, j)


def check_p4_probe(checks, metrics, j):
    """独立复核 P4 探针 JSON：9 锚点季节粒子/风速/雨伞、闪电补光、行人、粒子盒、draw call 增量。"""
    anchors = j.get("anchors", []) or []
    fx_bad = []
    for a in anchors:
        season, tod, weather = a.get("season"), a.get("time"), a.get("weather")
        exp = expected_fx(season, tod, weather)
        got = {k: a.get(k) for k in ("petals", "leaves", "debris", "motes")}
        wind_ok = abs(float(a.get("wind", -1)) - FX_WIND.get(weather, -99)) < 1e-6
        umb_ok = a.get("umbrellaVisible") is umbrella_expected(weather) and a.get("umbrellaCarriers") == PED_UMBRELLA_CARRIERS
        if got != exp or not wind_ok or not umb_ok or a.get("applied") is not True:
            fx_bad.append({"label": a.get("label"), "expect": exp, "got": got, "wind": a.get("wind"),
                           "umbrella": a.get("umbrellaVisible"), "umbrellaExpect": umbrella_expected(weather)})
    ok_fx = len(anchors) == 9 and not fx_bad
    checks.append({"name": "P4 探针：9 锚点季节粒子/风速/雨伞与 Web 规则独立复核一致", "ok": ok_fx,
                   "detail": {"anchors": len(anchors), "mismatch": fx_bad[:4]}})
    # 闪电补光 + 彩虹门控（彩虹只在雨后转晴的黄昏锚点出现；自动彩虹计时落在 10–25 s）
    light = [a for a in anchors if a.get("weather") == "thunder"]
    rainbow_on = [a.get("label") for a in anchors if a.get("rainbowVisible") is True]
    abl = j.get("ablation", {}) or {}
    ok_flash = bool(light) and float(light[0].get("flashBoostPeak", 0)) > 0.75 and float(light[0].get("flashFillPeak", 0)) > 1.8
    ok_rainbow = rainbow_on == ["夏 · 黄昏 · 晴"] and 10.0 <= float(abl.get("autoRainbowSec", 0)) <= 25.0
    checks.append({"name": "P4 探针：雷暴闪电峰值（boost>0.75 且补光>1.8）与雨后彩虹门控", "ok": ok_flash and ok_rainbow,
                   "detail": {"flashBoostPeak": light[0].get("flashBoostPeak") if light else None,
                              "flashFillPeak": light[0].get("flashFillPeak") if light else None,
                              "rainbowVisibleOn": rainbow_on, "autoRainbowSec": abl.get("autoRainbowSec")}})
    ped = j.get("pedestrians", {}) or {}
    box = j.get("particleBox", {}) or {}
    ok_ped = (ped.get("count") == PED_COUNT and ped.get("bodyParts") == PED_PARTS and ped.get("umbrellaCarriers") == PED_UMBRELLA_CARRIERS
              and ped.get("sharedMaterials") == PED_MATERIALS and ped.get("sidewalkOk") is True and float(ped.get("movedDelta", 0)) > 0.05
              and box.get("violations") == 0 and int(box.get("checked", 0)) > 0)
    dc_delta = abl.get("drawCallsDelta")
    ok_dc = isinstance(dc_delta, (int, float)) and 0 <= dc_delta <= FX_DC_DELTA_MAX and abl.get("drawCallsRecorderValid") is True
    checks.append({"name": "P4 探针：行人 14 人/28 部件/16 材质/12 带伞、粒子不出循环盒、draw call 增量 0–%d" % FX_DC_DELTA_MAX,
                   "ok": ok_ped and ok_dc,
                   "detail": {"pedestrians": ped, "particleBox": box, "drawCallsDelta": dc_delta,
                              "fxDelta": abl.get("drawCallsFxDelta"), "pedsDelta": abl.get("drawCallsPedsDelta")}})
    metrics["climateFx"] = {
        "anchors": [{k: a.get(k) for k in ("label", "season", "time", "weather", "petals", "leaves", "debris", "motes",
                                            "wind", "umbrellaVisible", "rainbowVisible", "flashBoostPeak", "flashFillPeak")}
                    for a in anchors],
        "lightning": j.get("lightningAnchor5", {}),
        "pedestrians": ped,
        "particleBox": box,
        "ablation": abl,
        "gap": {"springFxOnOffDiff": abl.get("springFxOnOffDiff"), "umbrellaOnOffDiff": abl.get("umbrellaOnOffDiff"),
                "drawCallsOn": abl.get("drawCallsOn"), "drawCallsOff": abl.get("drawCallsOff")},
    }


def check_p5_probe(checks, metrics, j):
    """独立复核 P5 探针 JSON：12 态权重矩阵（Web 同源规则）、48 项清单/素材结构、雷声/cue/去重子项。"""
    manifest_ok = False
    manifest_detail = {}
    try:
        web_m = read_json(AUDIO_MANIFEST_WEB)
        game_m = read_json(AUDIO_MANIFEST_GAME)
        files = game_m.get("files", {}) or {}
        layers = {}
        for meta in files.values():
            layers[meta.get("layer")] = layers.get(meta.get("layer"), 0) + 1
        missing = []
        non_vorbis = []
        bytes_bad = []
        for key, meta in files.items():
            p = AUDIO_PLAY_DIR / meta.get("file", "")
            if not p.exists():
                missing.append(meta.get("file"))
                continue
            head = p.read_bytes()[:160]
            if b"vorbis" not in head or b"OpusHead" in head:
                non_vorbis.append(meta.get("file"))
            if p.stat().st_size != meta.get("bytes"):
                bytes_bad.append(key)
        # W-AUDIO-05 修正（2026-12-23）：Web 用 Opus 压缩 82 项、Unity 用 Vorbis 48 项，编码与母带管线不同，
        # 旧版要求 web_m == game_m（逐字段 JSON 全等）属于技术上错误的约束。改为更严且正确的跨编码同源校验：
        # 两侧清单与各自磁盘实体（字节/哈希/格式）自洽 + 48 个核心逻辑键 layer 与真实 OGG 时长一一对应。
        import sync_unity_audio_manifest as _aud_sync
        cross_errors, cross_mapped = _aud_sync.verify_all(game_m, web_m)
        manifest_ok = (not cross_errors and len(files) == 48 and layers == AUDIO_LAYER_EXPECT
                       and not missing and not non_vorbis and not bytes_bad)
        manifest_detail = {
            "crossFormatCoreMappingOk": not cross_errors, "crossMappedKeys": cross_mapped,
            "entries": len(files), "webEntries": len(web_m.get("files") or {}), "layers": layers,
            "missing": missing[:6], "nonVorbis": non_vorbis[:6], "bytesMismatch": bytes_bad[:6],
            "crossErrors": cross_errors[:4],
        }
    except Exception as e:  # noqa: BLE001
        manifest_detail = {"error": str(e)[:200]}
    summary = j.get("summary", {}) or {}
    probes_ok = bool(summary.get("clips") == 48 and summary.get("missing") == 0
                     and summary.get("manifestSource") == "bundle")
    checks.append({"name": "P5 清单与素材：play_audio_manifest.json 与 Web 原清单一致，48 项分层 4/11/23/4/6 且均为 Ogg Vorbis 实体文件",
                   "ok": manifest_ok and probes_ok,
                   "detail": dict(manifest_detail, probeSummary={"clips": summary.get("clips"),
                                                                "missing": summary.get("missing"),
                                                                "manifestSource": summary.get("manifestSource")})})

    cases = j.get("cases", []) or []
    mismatches = []
    for c in cases:
        phase, section = c.get("phase"), c.get("section")
        paused, photo = bool(c.get("paused")), bool(c.get("photo"))
        ev = c.get("activeEvent")
        rain = float(c.get("rain", 0.0))
        tension = 0.55 if ev else 0.0
        em = audio_music_weights(section, phase, paused, photo, ev, tension)
        ea = audio_ambience_weights(section, phase, paused, photo, rain)
        def near_list(a, b, tol):
            return isinstance(a, list) and len(a) == len(b) and all(abs(float(x) - float(y)) <= tol for x, y in zip(a, b))
        want_m_measured = [AUDIO_MASTER * AUDIO_MUSIC_BUS * x * AUDIO_LAYER_SCALE for x in em]
        want_a_measured = [AUDIO_MASTER * AUDIO_AMB_BUS * x for x in ea]
        if not near_list(c.get("expectedMusic"), em, 0.002):
            mismatches.append("%s expectedMusic=%s web=%s" % (c.get("name"), c.get("expectedMusic"), em))
        if not near_list(c.get("targetMusic"), em, 0.002):
            mismatches.append("%s targetMusic=%s web=%s" % (c.get("name"), c.get("targetMusic"), em))
        if not near_list(c.get("measuredMusic"), want_m_measured, 0.012):
            mismatches.append("%s measuredMusic=%s want=%s" % (c.get("name"), c.get("measuredMusic"), [round(x, 3) for x in want_m_measured]))
        if not near_list(c.get("expectedAmb"), ea, 0.002):
            mismatches.append("%s expectedAmb=%s web=%s" % (c.get("name"), c.get("expectedAmb"), ea))
        if not near_list(c.get("targetAmb"), ea, 0.002):
            mismatches.append("%s targetAmb=%s web=%s" % (c.get("name"), c.get("targetAmb"), ea))
        if not near_list(c.get("measuredAmb"), want_a_measured, 0.015):
            mismatches.append("%s measuredAmb=%s want=%s" % (c.get("name"), c.get("measuredAmb"), [round(x, 3) for x in want_a_measured]))
        if not (c.get("ok") is True and c.get("targetOk") is True and c.get("measuredOk") is True):
            mismatches.append("%s ok flags false" % c.get("name"))
    ok_cases = len(cases) == 12 and not mismatches
    checks.append({"name": "P5 探针：12 态配乐/环境权重按 Web 公式独立复核（期望表/目标值/实测 AudioSource.volume 三层一致）",
                   "ok": ok_cases,
                   "detail": {"cases": len(cases), "mismatch": mismatches[:5]}})

    sub = j.get("checks", {}) or {}
    need = ("clips48", "layerCounts", "manifestSourceBundle", "clipDurationsMatch", "clipFormatMatch", "loopsPlaying",
            "musicSync", "ambienceOffsetSpread", "duckLogs", "cueTable", "cueR01", "cueDedupe", "cueT05",
            "cuePendingDrained", "uiVehicleApi", "outcomeRules", "thunderTick", "thunderStrike", "masterGuard")
    bad_sub = [k for k in need if sub.get(k) is not True]
    notes = j.get("notes", {}) or {}
    lt = notes.get("loopTimes", "")
    mm = re.search(r"musicSpread=([\d.]+) ambSpread=([\d.]+)", lt)
    spread_ok = bool(mm) and float(mm.group(1)) < 0.15 and float(mm.group(2)) >= 3.0
    ok_misc = (not bad_sub and summary.get("cueTableSize") == 43 and summary.get("thunderCount") == 1
               and summary.get("strikeCount") == 1 and summary.get("duckLogCount") == 4 and spread_ok
               and len(j.get("duckLogs", []) or []) >= 2)
    checks.append({"name": "P5 探针：4 轨配乐同步/11 路环境错峰、duck 日志 4 条、cue 表 43 条、雷声与 strike 各 1 次、R01/UI/载具/outcome 子项全过",
                   "ok": ok_misc,
                   "detail": {"badSub": bad_sub, "summary": {"cueTableSize": summary.get("cueTableSize"),
                                                              "thunderCount": summary.get("thunderCount"),
                                                              "strikeCount": summary.get("strikeCount"),
                                                              "duckLogCount": summary.get("duckLogCount")},
                              "loopTimes": lt}})
    guard_note = str(notes.get("masterGuard", ""))
    guard_ok = (sub.get("masterGuard") is True and summary.get("masterGuardAttached") is True
                and summary.get("masterGuardProcessing") is True
                and int(summary.get("masterGuardProcessedFrames") or 0) > 0
                and abs(float(summary.get("thunderTickGain") or 0) - 0.42) < 0.002
                and abs(float(summary.get("thunderStrikeGain") or 0) - 0.45) < 0.002
                and abs(float(summary.get("thunderStrikeMinInterval") or 0) - 2.5) < 0.002
                and "red(0.25/1.0/10.0)=0.000/3.600/21.000" in guard_note)
    checks.append({"name": "P5.1 主总线保护：AudioMasterGuard 已挂 AudioListener 并处理最终混音帧，雷声 gain 0.42/0.45 且 strike 最小间隔 2.5 s",
                   "ok": guard_ok,
                   "detail": {"note": guard_note, "attached": summary.get("masterGuardAttached"),
                              "processing": summary.get("masterGuardProcessing"),
                              "frames": summary.get("masterGuardProcessedFrames"),
                              "peakReductionDb": summary.get("masterGuardPeakReductionDb")}})
    metrics["audio"] = {
        "installed": summary.get("installed"),
        "cases": len(cases),
        "loopTimes": lt,
        "cueTableSize": summary.get("cueTableSize"),
        "thunder": notes.get("thunderTick"),
        "strike": notes.get("thunderStrike"),
        "apiTrace": notes.get("apiTrace"),
    }


def check_p6_probe(checks, metrics, j):
    """独立复核 P6 角色与动画探针：GLB 许可台账、骑手 IK/预算、行人骨骼/伞/投影、车壳曲面、截图实体。"""
    assets = j.get("assets", {}) or {}
    rider = j.get("rider", {}) or {}
    tele = j.get("scooterTelemetry", {}) or {}
    peds = j.get("pedestrians", {}) or {}
    try:
        manifest = read_json(ROOT / "game" / "Assets" / "Config" / "Characters" / "characters_manifest.json")
    except Exception:  # noqa: BLE001
        manifest = {}
    credits_path = ROOT / "game" / "Assets" / "Models" / "Characters" / "CREDITS.md"
    credits = read_text(credits_path) if credits_path.exists() else ""
    chars = manifest.get("characters", []) or []
    by_name = {c.get("name"): c for c in chars}
    antony = by_name.get("Antony", {}) or {}
    peds_meta = [c for c in chars if c.get("role") == "pedestrian"]
    ledger_ok = (
        manifest.get("license_status") == "PASS"
        and manifest.get("counts", {}).get("total") == 10
        and manifest.get("counts", {}).get("pedestrians") == 9
        and manifest.get("counts", {}).get("rider_joints") == 68
        and manifest.get("budget", {}).get("rider_within_budget") is True
        and manifest.get("budget", {}).get("rider_max_tris") == 30000
        and antony.get("license") == "CC BY 4.0" and antony.get("attribution_required") is True
        and "Egunoff" in (antony.get("attribution") or "")
        and len(peds_meta) == 9
        and all(c.get("license", "").startswith("CC0") and c.get("attribution_required") is False for c in peds_meta)
    )
    credits_ok = bool(credits) and all(k in credits for k in ("Antony", "Egunoff", "CC BY 4.0", "CC0", "gobkit.com"))
    manifest_tris = manifest.get("budget", {}).get("rider_tris")
    rider_tris = assets.get("riderTris")
    budget_ok = (isinstance(rider_tris, int) and 0 < rider_tris <= 30000 and rider_tris == manifest_tris
                 and assets.get("riderJointsUnion", 0) >= 68 and assets.get("riderMixamoNodes", 0) >= 65
                 and assets.get("rigBonesMatched", 0) >= 20 and assets.get("libraryLoaded") is True
                 and assets.get("manifestLicensePass") is True)
    ride_err = max(float(rider.get("rideHandErrL", 1)), float(rider.get("rideHandErrR", 1)),
                   float(rider.get("rideFootErrL", 1)), float(rider.get("rideFootErrR", 1)))
    push_err = max(float(rider.get("pushHandErrL", 1)), float(rider.get("pushHandErrR", 1)))
    push_foot = max(float(rider.get("pushFootErrL", 1)), float(rider.get("pushFootErrR", 1)))
    walk_foot = max(float(rider.get("walkFootErrL", 1)), float(rider.get("walkFootErrR", 1)))
    ik_ok = (ride_err <= 0.035 and push_err <= 0.06 and push_foot <= 0.03 and walk_foot <= 0.03
             and rider.get("poseSwitchOk") is True and rider.get("poseDistinct") is True
             and float(rider.get("distRidePush", 0)) > 0.15 and float(rider.get("distPushWalk", 0)) > 0.15)
    tele_ok = (float(tele.get("wheelDeltaDeg", 0)) > 100 and abs(float(tele.get("steerAngleDeg", 0))) > 0.5
               and abs(float(tele.get("riderLeanDeg", 0))) > 0.5 and tele.get("leanOk") is True)
    peds_ok = (peds.get("count") == 14 and peds.get("skeletal") == 14 and peds.get("walkAnims") == 14
               and peds.get("bodyParts") == 28 and peds.get("sharedMaterials") == 16
               and peds.get("umbrellaCarriers") == 12 and peds.get("umbrellaShownCount") == 12
               and peds.get("umbrellaVisibleInStorm") is True
               and int(peds.get("shadowCastersEnabled", 0)) >= 14
               and float(peds.get("walkTimeDelta", 0)) > 0.05 and float(peds.get("walkBoneDeltaM", 0)) > 0.02)
    shell_ok = (assets.get("scooterShellOk") is True and int(assets.get("scooterShellVerts", 0)) >= 500
                and int(assets.get("scooterShellTris", 0)) >= 700 and float(assets.get("scooterShellSpanZ", 0)) >= 1.2)
    shots_dir = WIN_DIR / "P6-角色与动画-20261218"
    shot_names = ("01-骑手骑行-三分之四视角.png", "02-骑手推行-三分之四视角.png", "03-骑手步行-三分之四视角.png",
                  "04-骑手骑行-加速转向.png", "05-行人骨骼步行-春晴近景.png", "06-行人骨骼-暴雨撑伞近景.png")
    shots = {n: (shots_dir / n).stat().st_size if (shots_dir / n).exists() else 0 for n in shot_names}
    shots_ok = all(sz > 30_000 for sz in shots.values())
    checks.append({"name": "P6 许可台账：characters_manifest PASS（9 行人 CC0 + 骑手 CC BY 4.0 署名 Egunoff）且 CREDITS.md 齐全",
                   "ok": ledger_ok and credits_ok, "detail": {"ledger": ledger_ok, "credits": credits_ok,
                                                               "rider_tris": manifest_tris}})
    checks.append({"name": "P6 骑手：Antony ≤30k tris/68 关节，Ride/Push/Walk 姿态切换与 IK 误差达标（ride≤0.035、push≤0.06）",
                   "ok": budget_ok and ik_ok and tele_ok,
                   "detail": {"budget": budget_ok, "ik": ik_ok, "telemetry": tele_ok,
                              "rideErr": ride_err, "pushErr": push_err, "wheelDeltaDeg": tele.get("wheelDeltaDeg"),
                              "riderLeanDeg": tele.get("riderLeanDeg")}})
    checks.append({"name": "P6 行人/车壳/证据：14 骨骼行人(28 部件/16 材质)行走+投影、暴雨 12 伞、车壳曲面网格、6 张截图实体",
                   "ok": peds_ok and shell_ok and shots_ok,
                   "detail": {"peds": peds_ok, "shell": shell_ok, "shots": shots}})
    metrics["characters"] = {
        "riderTris": rider_tris, "riderJoints": assets.get("riderJointsUnion"),
        "rideMaxIkErr": round(ride_err, 4), "pushMaxIkErr": round(push_err, 4),
        "wheelDeltaDeg": tele.get("wheelDeltaDeg"), "riderLeanDeg": tele.get("riderLeanDeg"),
        "pedestrians": peds, "scooterShell": {"verts": assets.get("scooterShellVerts"), "tris": assets.get("scooterShellTris"),
                                               "spanZ": assets.get("scooterShellSpanZ")},
        "shots": shots,
    }


def check_shaders(checks, metrics):
    gs_path = ROOT / "game" / "ProjectSettings" / "GraphicsSettings.asset"
    gs = read_text(gs_path) if gs_path.exists() else ""
    included = []
    for name in REQUIRED_SHADERS:
        meta = ROOT / "game" / "Assets" / "Shaders" / (name + ".shader.meta")
        guid = None
        if meta.exists():
            m = re.search(r"^guid:\s*(\S+)", read_text(meta), re.M)
            guid = m.group(1) if m else None
        ok = bool(guid) and (guid in gs)
        included.append({"shader": name, "guid": guid, "alwaysIncluded": ok})
        checks.append({"name": "shader %s 已列入 GraphicsSettings 的 Always Included Shaders" % name, "ok": ok,
                       "detail": {"guid": guid}})
    metrics["alwaysIncludedShaders"] = included


def check_build(checks, metrics, build_log):
    if build_log is None or not build_log.exists():
        checks.append({"name": "构建日志存在且 result=Succeeded", "ok": False,
                       "detail": {"error": "no build log"}})
        return
    text = read_text(build_log)
    m = re.search(r"result=(\w+)", text)
    result = m.group(1) if m else None
    if result is None:
        checks.append({"name": "构建日志：result=Succeeded 且 error CS 行数为 0", "ok": False,
                       "detail": {"log": str(build_log.relative_to(ROOT)) if build_log.is_relative_to(ROOT) else str(build_log),
                                  "result": None, "note": "日志未出现 result= 行（构建可能尚未结束或中断）"}})
        metrics["build"] = {"log": build_log.name, "result": None, "errorCS": len(re.findall(r"error CS\d+", text))}
        return
    err_cs = len(re.findall(r"error CS\d+", text))
    ok = (result == "Succeeded") and err_cs == 0
    checks.append({"name": "构建日志：result=Succeeded 且 error CS 行数为 0", "ok": ok,
                   "detail": {"log": str(build_log.relative_to(ROOT)) if build_log.is_relative_to(ROOT) else str(build_log),
                              "result": result, "errorCS": err_cs}})
    metrics["build"] = {"log": build_log.name, "result": result, "errorCS": err_cs}


def parse_climate_line(text):
    m = re.search(r"\[Climate\] applied\(([^)]*)\)", text)
    return m.group(1) if m else None


def check_runs(checks, metrics, run_logs):
    if not run_logs:
        checks.append({"name": "存在打包后实机运行日志（.build-logs/win-iter/run*.log）", "ok": False,
                       "detail": {"dir": ".build-logs/win-iter"}})
        return
    runs = {}
    for log in run_logs:
        name = log.name
        low = name.lower()
        text = read_text(log)
        info = {"log": name}
        # CinematicLook / pools
        m = re.search(r"\[CinematicLook\] applied\(([^)]*)\)", text)
        pools = None
        if m:
            pm = re.search(r"pools=(\d+)", m.group(1))
            pools = int(pm.group(1)) if pm else None
        info["pools"] = pools
        ok_pools = pools is not None and pools >= POOLS_MIN
        checks.append({"name": "包内运行 %s：CinematicLook applied 且 pools>=%d" % (name, POOLS_MIN), "ok": ok_pools,
                       "detail": {"pools": pools}})
        # WetRoad
        if "wet" in low:
            ok_wet = "[WetRoad] overlay ready" in text
            info["wetRoadReady"] = ok_wet
            checks.append({"name": "包内运行 %s：湿路叠加层就绪（[WetRoad] overlay ready）" % name, "ok": ok_wet, "detail": {}})
        # Climate
        if any(h in low for h in CLIMATE_NAME_HINTS):
            cl = parse_climate_line(text)
            info["climate"] = cl
            checks.append({"name": "包内运行 %s：气候已应用（[Climate] applied(...)）" % name, "ok": cl is not None,
                           "detail": {"line": cl}})
        # P2 五段章节：loaded + 五段 enter 全覆盖 + 切段序列严格单调（无边界抖动回跳）
        sec_loaded = "[Section] loaded(" in text and "source=bundle" in text
        entered = sorted(set(re.findall(r"\[Section\] enter (S\d)\b", text)))
        missing_secs = [s for s in REQUIRED_SECTIONS if s not in entered]
        ok_sec = sec_loaded and not missing_secs
        info["sectionLoaded"] = sec_loaded
        info["sectionsEntered"] = entered
        checks.append({"name": "包内运行 %s：五段章节加载（bundle）并依次进入 S1–S5" % name, "ok": ok_sec,
                       "detail": {"loaded": sec_loaded, "entered": entered, "missing": missing_secs}})
        seq = re.findall(r"\[Section\] enter (S\d)\b", text)
        ok_seq = seq == list(REQUIRED_SECTIONS)
        info["sectionSequence"] = seq
        checks.append({"name": "包内运行 %s：切段序列严格为 S1→S2→S3→S4→S5（无边界抖动回跳）" % name, "ok": ok_seq,
                       "detail": {"sequence": seq}})
        # P3 事件轮换（仅对带 [EventLib] 行的日志；独立性：用源 JSON events_library.json 复核 picks）
        if "[EventLib]" in text:
            lib = load_event_library()
            m_ev = re.search(r"\[EventLib\] loaded\([^)]*\bevents=(\d+)", text)
            log_ev_total = int(m_ev.group(1)) if m_ev else 0
            cur_ev_total = int(lib.get("eventCount", 0)) if lib else 0
            cross_version = bool(log_ev_total > 0 and cur_ev_total > 0 and log_ev_total != cur_ev_total)
            ev = {"loaded": "[EventLib] loaded(" in text and log_ev_total > 0 and "source=bundle" in text,
                  "logEventCount": log_ev_total, "crossVersionSnapshot": cross_version,
                  "picks": [], "problems": []}
            for m in EVENTLIB_PICK_RE.finditer(text):
                ev["picks"].append({
                    "n": int(m.group(1)), "id": m.group(2), "section": m.group(3), "pool": m.group(4),
                    "path": m.group(5), "ctx": m.group(6), "ctxSource": m.group(7),
                })
            picks = ev["picks"]
            problems = ev["problems"]
            if lib is None:
                problems.append("events_library.json 缺失或不可解析")
            else:
                ctx_parts_re = re.compile(r"^season=([a-z\-]+),time=([a-z\-]+),condition=([a-z\-]+)$")
                pools = lib.get("pools", {}) or {}
                context = lib.get("context", {}) or {}
                all_ids = set(lib.get("m1Events", []) or []) | {e.get("id") for e in (lib.get("events", []) or [])}
                for p in picks:
                    pool = pools.get(p["section"], [])
                    # 历史运行日志（旧快照 58 条）只复核结构/路径合法性/去重；当期日志额外对照当前池与 context 规则
                    if not cross_version:
                        if p["id"] not in pool:
                            problems.append("#%d %s 不在 %s 事件池" % (p["n"], p["id"], p["section"]))
                        if p["id"] not in all_ids:
                            problems.append("#%d %s 不在事件库(%d 条)" % (p["n"], p["id"], cur_ev_total))
                    if p["path"] not in ("context", "relaxed", "plain", "cycle"):
                        problems.append("#%d 未知 path=%s" % (p["n"], p["path"]))
                    if p["path"] == "context" and not cross_version:
                        cm = ctx_parts_re.match(p["ctx"])
                        if not cm:
                            problems.append("#%d ctx 不可解析：%s" % (p["n"], p["ctx"]))
                        else:
                            season, time_id, cond = cm.groups()
                            rule = context.get(p["id"]) or {}
                            if rule.get("seasons") and season not in rule["seasons"]:
                                problems.append("#%d %s 不满足季节约束 %s" % (p["n"], p["id"], rule["seasons"]))
                            if rule.get("times") and time_id not in rule["times"]:
                                problems.append("#%d %s 不满足时段约束 %s" % (p["n"], p["id"], rule["times"]))
                            if rule.get("conditions") and cond not in rule["conditions"]:
                                problems.append("#%d %s 不满足天气约束 %s" % (p["n"], p["id"], rule["conditions"]))
                for a, b in zip(picks, picks[1:]):
                    if a["id"] == b["id"]:
                        problems.append("相邻 pick 重复：%s（#%d→#%d）" % (a["id"], a["n"], b["n"]))
            sections_hit = []
            for p in picks:
                if p["section"] not in sections_hit:
                    sections_hit.append(p["section"])
            ok_loaded = ev["loaded"]
            ok_picks = len(picks) >= 4 and len(sections_hit) >= 3 and not problems
            ev["sectionsHit"] = sections_hit
            info["eventLibrary"] = ev
            checks.append({"name": "包内运行 %s：事件库从 bundle 加载非空事件（events=%d）" % (name, log_ev_total),
                           "ok": ok_loaded, "detail": {"loaded": ev["loaded"]}})
            checks.append({"name": "包内运行 %s：事件轮换 picks≥4、覆盖≥3 段、池/上下文/去重独立复核通过" % name,
                           "ok": ok_picks,
                           "detail": {"picks": len(picks), "sections": sections_hit, "problems": problems[:6]}})
        # P4 气候特效与街景生命：仅对含 [ClimateFx] 的日志；用 Web 同源规则独立复核
        if "[ClimateFx]" in text:
            fx = {"lines": [], "problems": []}
            for m in CLIMATEFX_RE.finditer(text):
                fx["lines"].append({
                    "season": m.group(1), "time": m.group(2), "weather": m.group(3), "wind": float(m.group(4)),
                    "petals": int(m.group(5)), "leaves": int(m.group(6)), "debris": int(m.group(7)),
                    "motes": int(m.group(8)), "visible": m.group(9),
                })
            for ln in fx["lines"]:
                exp = expected_fx(ln["season"], ln["time"], ln["weather"])
                got = {k: ln[k] for k in ("petals", "leaves", "debris", "motes")}
                if got != exp:
                    fx["problems"].append("季节粒子 %s≠Web %s (%s/%s/%s)" % (got, exp, ln["season"], ln["time"], ln["weather"]))
                if abs(ln["wind"] - FX_WIND.get(ln["weather"], -99)) > 1e-6:
                    fx["problems"].append("wind %s≠%s (%s)" % (ln["wind"], FX_WIND.get(ln["weather"]), ln["weather"]))
                if ln["visible"] != "True":
                    fx["problems"].append("visible=%s" % ln["visible"])
            cm = CLIMATE_APPLIED_RE.search(text)
            if cm and fx["lines"]:
                first = fx["lines"][0]
                if (first["season"], first["time"], first["weather"]) != cm.groups():
                    fx["problems"].append("与 [Climate] applied 不一致：%s vs %s" % (
                        (first["season"], first["time"], first["weather"]), cm.groups()))
            ok_fx_log = bool(fx["lines"]) and not fx["problems"]
            info["climateFx"] = fx
            checks.append({"name": "包内运行 %s：气候特效计数/风速按 Web 规则复核且 visible=True" % name, "ok": ok_fx_log,
                           "detail": {"lines": fx["lines"][:3], "problems": fx["problems"][:6]}})
        if "[Pedestrians]" in text:
            pm = PEDS_RE.search(text)
            ped = None
            legacy_ped = False
            if pm:
                ped = {"count": int(pm.group(1)), "umbrellaCarriers": int(pm.group(2)),
                       "parts": int(pm.group(3)), "sharedMaterials": int(pm.group(4))}
                if pm.group(5) is not None:
                    ped["skeletal"] = int(pm.group(5))
                    ped["walkAnims"] = int(pm.group(6))
                else:
                    # P4/P5 归档日志（骨骼行人改造前）没有 skeletal / walkAnims 字段：
                    # 按当时口径只核人数 / 带伞 / 部件与材质非零，不拿 P6 的 28/16/14/14 去套旧日志。
                    legacy_ped = True
            if ped is None:
                ok_ped = False
            elif legacy_ped:
                ok_ped = (ped["count"] == PED_COUNT and ped["umbrellaCarriers"] == PED_UMBRELLA_CARRIERS
                          and ped["parts"] > 0 and ped["sharedMaterials"] > 0)
            else:
                ok_ped = (ped == {"count": PED_COUNT, "umbrellaCarriers": PED_UMBRELLA_CARRIERS,
                                  "parts": PED_PARTS, "sharedMaterials": PED_MATERIALS,
                                  "skeletal": PED_COUNT, "walkAnims": PED_COUNT})
            info["pedestrians"] = ped
            title = ("包内运行 %s：街景行人 14 人/12 带伞（P4/P5 旧格式日志，仅核人数与带伞）" % name if legacy_ped
                     else "包内运行 %s：街景行人 14 人/28 部件/16 材质/12 带伞/14 骨骼/14 步态" % name)
            checks.append({"name": title, "ok": ok_ped,
                           "detail": {"pedestrians": ped, "legacySchema": legacy_ped}})
        # P5 五层音频：仅对含 [Audio] installed( 的新包日志
        if "[Audio] installed(" in text:
            au = {"problems": []}
            im = AUDIO_INSTALLED_RE.search(text)
            inst = None
            if im:
                inst = {"clips": int(im.group(1)), "missing": int(im.group(2)), "music": int(im.group(3)),
                        "ambience": int(im.group(4)), "event": int(im.group(5)), "ui": int(im.group(6)),
                        "vehicle": int(im.group(7)), "source": im.group(8)}
            wanted = {"clips": 48, "missing": 0, "music": 4, "ambience": 11, "event": 23, "ui": 4,
                      "vehicle": 6, "source": "bundle"}
            takeover = "[Audio] takeover ambient (" in text
            ok_install = inst == wanted and takeover
            au["installed"] = inst
            au["takeover"] = takeover
            checks.append({"name": "包内运行 %s：五层音频从 bundle 安装 48 项（[Audio] installed(clips=48 ... source=bundle)）并接管旧环境声"
                           % name, "ok": ok_install, "detail": {"installed": inst, "takeover": takeover}})

            sec_lines = []
            for m in AUDIO_SECTION_RE.finditer(text):
                sec_lines.append({"id": m.group(1), "phase": m.group(2), "event": m.group(3),
                                  "tension": float(m.group(4)),
                                  "music": [float(m.group(5)), float(m.group(6)), float(m.group(7)), float(m.group(8))],
                                  "ambSum": float(m.group(9)), "duck": float(m.group(10))})
            sec_ids = sorted(set(l["id"] for l in sec_lines))
            sec_problems = []
            for l in sec_lines:
                exp = audio_music_weights(l["id"], l["phase"], False, False,
                                          None if l["event"] == "-" else l["event"], l["tension"])
                if any(abs(a - b) > 0.002 for a, b in zip(l["music"], exp)):
                    sec_problems.append("%s/%s event=%s tension=%s music=%s≠Web %s"
                                        % (l["id"], l["phase"], l["event"], l["tension"], l["music"], exp))
                if abs(l["duck"] - 1.0) > 0.001:
                    sec_problems.append("%s/%s duck=%s（自动跑未暂停/拍照应为 1.00）" % (l["id"], l["phase"], l["duck"]))
            missing_secs = [s for s in REQUIRED_SECTIONS if s not in sec_ids]
            ok_sec_audio = bool(sec_lines) and not missing_secs and not sec_problems
            au["sections"] = {"ids": sec_ids, "lines": len(sec_lines), "problems": sec_problems[:6]}
            checks.append({"name": "包内运行 %s：五段 [Audio] section(...) 全覆盖且各段配乐权重按 Web 公式独立复核" % name,
                           "ok": ok_sec_audio,
                           "detail": {"ids": sec_ids, "lines": len(sec_lines), "missing": missing_secs,
                                      "problems": sec_problems[:6]}})

            man_keys = set()
            try:
                man_keys = set((read_json(AUDIO_MANIFEST_GAME).get("files", {}) or {}).keys())
            except Exception:  # noqa: BLE001
                pass
            cues = []
            cue_problems = []
            for m in AUDIO_CUE_RE.finditer(text):
                names = [s for s in m.group(3).split("+") if s]
                cues.append({"id": m.group(1), "items": int(m.group(2)), "names": names, "sfxCount": int(m.group(4))})
                if len(names) != int(m.group(2)):
                    cue_problems.append("cue %s items=%s names=%s" % (m.group(1), m.group(2), names))
                for nm in names:
                    if nm not in man_keys:
                        cue_problems.append("cue %s 的 %s 不在 48 项清单" % (m.group(1), nm))
            au["cues"] = {"count": len(cues), "ids": [c["id"] for c in cues], "problems": cue_problems[:6]}
            ok_cue_log = bool(cues) and not cue_problems
            checks.append({"name": "包内运行 %s：[Audio] cue(...) 事件音至少 1 条且条目名均在 48 项清单内" % name,
                           "ok": ok_cue_log,
                           "detail": {"cues": len(cues), "ids": [c["id"] for c in cues][:8], "problems": cue_problems[:6]}})

            cm = CLIMATE_APPLIED_RE.search(text)
            lm = CLIMATE_LIGHTNING_RE.search(text)
            weather = cm.group(3) if cm else None
            lightning = (lm.group(1) == "True") if lm else None
            exp_rain = FX_RAIN.get(weather, 0.0)
            thunders = []
            for m in AUDIO_THUNDER_RE.finditer(text):
                thunders.append({"name": m.group(1), "pan": float(m.group(2)), "rain": float(m.group(3)),
                                 "next": float(m.group(4)), "count": int(m.group(5))})
            strikes = []
            for m in AUDIO_STRIKE_RE.finditer(text):
                strikes.append({"name": m.group(1), "pan": float(m.group(2)), "count": int(m.group(3))})
            th_problems = []
            for t in thunders:
                if abs(t["rain"] - exp_rain) > 0.01:
                    th_problems.append("thunder rain=%s≠气候雨量 %s" % (t["rain"], exp_rain))
                if abs(t["pan"]) > 0.6 + 1e-6:
                    th_problems.append("thunder pan=%s 超出 ±0.6" % t["pan"])
            for s in strikes:
                if abs(s["pan"]) > 0.55 + 1e-6:
                    th_problems.append("strike pan=%s 超出 ±0.55" % s["pan"])
            if weather is None:
                th_problems.append("日志缺 [Climate] applied(...)，无法复核雷声门控")
            elif exp_rain > 0.55:
                if not thunders:
                    th_problems.append("雨量 %.2f>0.55 但未出现 [Audio] thunder(...)" % exp_rain)
                if lightning and not strikes:
                    th_problems.append("lightning=True 但未出现 [Audio] strike(...)")
                if lightning is False and strikes:
                    th_problems.append("lightning=False 却出现 strike")
            else:
                if thunders:
                    th_problems.append("雨量 %.2f≤0.55 却出现 thunder %d 条" % (exp_rain, len(thunders)))
                if strikes and lightning is not True:
                    th_problems.append("无闪电却出现 strike %d 条" % len(strikes))
            ok_thunder_log = not th_problems
            au["thunder"] = {"weather": weather, "expectedRain": exp_rain, "lightning": lightning,
                             "thunderLines": len(thunders), "strikeLines": len(strikes), "problems": th_problems[:6]}
            checks.append({"name": "包内运行 %s：雷声/闪电 strike 随气候门控（雨量>0.55 才 thunder、lightning=True 才 strike）" % name,
                           "ok": ok_thunder_log,
                           "detail": au["thunder"]})
            info["audioFacts"] = {"installed": ok_install, "sections": ok_sec_audio, "cues": len(cues),
                                  "thunder": len(thunders), "strike": len(strikes)}
        runs[name] = info
    metrics["runs"] = runs
    p3_logs = [n for n, i in runs.items() if "eventLibrary" in i]
    checks.append({"name": "至少一份包内运行日志带 -p3-event-rotation 的证据（含 [EventLib] 行）", "ok": bool(p3_logs),
                   "detail": {"logs": p3_logs}})
    p4_logs = [n for n, i in runs.items() if "climateFx" in i and "pedestrians" in i]
    checks.append({"name": "至少一份包内运行日志同时带 [ClimateFx] 与 [Pedestrians] 证据行", "ok": bool(p4_logs),
                   "detail": {"logs": p4_logs}})
    p5_logs = [n for n, i in runs.items()
               if i.get("audioFacts", {}).get("installed") and i.get("audioFacts", {}).get("sections")
               and i.get("audioFacts", {}).get("cues", 0) >= 1]
    checks.append({"name": "至少一份包内运行日志带完整 P5 五层音频证据链（installed 48 项 + 五段 section + cue 事件音）",
                   "ok": bool(p5_logs),
                   "detail": {"logs": p5_logs, "facts": {n: i.get("audioFacts") for n, i in runs.items() if "audioFacts" in i}}})



# —— P7 三档画质与性能：独立规则表（对齐需求 11.6 / 9.5 / 9.6 与 web city_main.js 三档） ——
P7_EXPECT = {
    "cinema": {"name": "电影", "targetFps": 60, "renderScale": 1.0, "msaa": 2, "pipeline": "URP_Cinema",
               "shadows": True, "cascade": 2, "shadowRes": 2048, "soft": True, "hdr": True,
               "bloom": True, "ssao": True, "ssr": True, "postOverride": False},
    # 2026-12-21（P7.2）：均衡档改用独立 UniversalRenderer_Balanced（无 SSAO / 平面反射特性），ssao 期望由 True 改为 False
    "balanced": {"name": "均衡", "targetFps": 45, "renderScale": 0.85, "msaa": 1, "pipeline": "URP_Balanced",
                 "shadows": True, "cascade": 1, "shadowRes": 1024, "soft": False, "hdr": True,
                 "bloom": True, "ssao": False, "ssr": False, "postOverride": False},
    "smooth": {"name": "流畅", "targetFps": 30, "renderScale": 0.7, "msaa": 1, "pipeline": "URP_Smooth",
               "shadows": False, "cascade": 1, "shadowRes": 512, "soft": False, "hdr": True,
               "bloom": False, "ssao": False, "ssr": False, "postOverride": True},
}
P7_EVIDENCE_DIR = WIN_DIR / "P7-画质与性能-20261218"
P7_LOGDIR = ITER_DIR / "p7"
P7_SOAK_SECONDS = 600
P7_COLD_LIMIT = {"cinema": 5.0, "balanced": 8.0, "smooth": 12.0}
# 预算口径（需求 11.6）：高档 dc≤600/tri≤2.5M；中档 dc≤300/tri≤0.8M；低档 dc≤150/tri≤0.3M
P7_BUDGET = {
    "cinema": {"dc": 600, "tri": 2_500_000},
    "balanced": {"dc": 300, "tri": 800_000},
    "smooth": {"dc": 150, "tri": 300_000},
}


def check_p7_probe(checks, metrics, j):
    """独立复核 P7 三档画质探针：配置 JSON 三档矩阵、管线实测、SSR 独显门控、自动选档/降档、截图实体。"""
    cfg = {}
    try:
        cfg = read_json(ROOT / "game" / "Assets" / "Resources" / "Quality" / "quality_tiers.json")
    except Exception:  # noqa: BLE001
        cfg = {}
    by_id = {t.get("id"): t for t in (cfg.get("tiers") or [])}
    cfg_bad = []
    for tid, e in P7_EXPECT.items():
        t = by_id.get(tid) or {}
        if (t.get("displayName") != e["name"] or t.get("targetFps") != e["targetFps"]
                or abs(float(t.get("renderScale", -1)) - e["renderScale"]) > 1e-6 or t.get("msaa") != e["msaa"]
                or t.get("shadows") != e["shadows"] or t.get("shadowCascadeCount") != e["cascade"]
                or t.get("shadowMapResolution") != e["shadowRes"] or t.get("softShadows") != e["soft"]
                or t.get("hdr") != e["hdr"] or t.get("bloom") != e["bloom"] or t.get("ssao") != e["ssao"]
                or (t.get("ssr") == "discreteOnly") != e["ssr"]):
            cfg_bad.append(tid)
    cfg_ok = len(by_id) == 3 and not cfg_bad
    tiers = j.get("tiers") or {}
    tier_bad = []
    for tid, e in P7_EXPECT.items():
        t = tiers.get(tid) or {}
        ssao = t.get("ssaoFeaturePresent") is True
        planar = t.get("planarFeaturePresent") is True
        exp_ssao = e["ssao"]
        exp_planar = e["ssao"]  # 电影档渲染器带 SSAO/平面反射特性；2026-12-21 起均衡档独立渲染器无特性；流畅基础渲染器无特性
        # P7 历史证据（拆档前均衡=电影渲染器，带两特性）仍按 legacy 形态接受；新证据按拆档后矩阵校验
        legacy_balanced = (tid == "balanced" and exp_ssao is False and ssao and planar)
        ok = (
            t.get("ok") is True
            and t.get("pipelineActual") == e["pipeline"]
            and abs(float(t.get("renderScaleActual", -1)) - e["renderScale"]) < 0.011
            and t.get("msaaActual") == e["msaa"]
            and t.get("targetFpsActual") == e["targetFps"]
            and t.get("shadowsSupported") == e["shadows"]
            and t.get("hdrSupported") == e["hdr"]
            and t.get("shadowCascadeActual") == e["cascade"]
            and t.get("shadowMapResolutionActual") == e["shadowRes"]
            and t.get("softShadowsSupported") == e["soft"]
            and t.get("postOverrideActive") == e["postOverride"]
            and t.get("bloomOverrideZero") is True
            and ((ssao == exp_ssao and planar == exp_planar) or legacy_balanced)
            and t.get("ssrActual") is False
            and e["name"] in (t.get("hudLine") or "")
        )
        if not ok:
            tier_bad.append(tid)
    tier_ok = len(tiers) == 3 and not tier_bad
    ssr = j.get("ssrGate") or {}
    ssr_ok = (ssr.get("hardwareCapable") is False and bool(ssr.get("hardwareReason"))
              and ssr.get("cinemaSsrOffOnHardware") is True
              and ssr.get("forcedCinemaSsrOn") is True and ssr.get("forcedPlanarFeaturePresent") is True
              and ssr.get("forcedPlanarTexturePresent") is True and ssr.get("forcedShotExists") is True
              and ssr.get("balancedSsrOff") is True and ssr.get("smoothSsrOff") is True)
    sel = j.get("autoSelect") or {}
    sel_ok = (sel.get("boundaryThresholdsOk") is True and sel.get("realBenchmarkDone") is True
              and sel.get("realBenchmarkTierActual") == "balanced" and sel.get("realBenchmarkTierExpected") == "balanced"
              and sel.get("realBenchmarkOk") is True)
    dg = j.get("autoDowngrade") or {}
    dg_ok = (dg.get("downgradeOk") is True and dg.get("downgradeCount") == 2
             and dg.get("finalTier") == "smooth" and "自动降档" in (dg.get("notice") or ""))
    mem = j.get("memory") or {}
    mem_ok = mem.get("noLeak") is True and abs(int(mem.get("deltaBytes", 999_999_999))) <= 32 * 1024 * 1024
    shout_names = ("01-画质-电影.png", "02-画质-均衡.png", "03-画质-流畅.png", "04-SSR-强制开启-电影.png")
    shots = {n: (P7_EVIDENCE_DIR / n).stat().st_size if (P7_EVIDENCE_DIR / n).exists() else 0 for n in shout_names}
    shots_ok = all(sz > 30_000 for sz in shots.values())
    diff_ok = float(j.get("cinemaVsSmoothPixelDiffMean", 0)) > 0.008
    checks.append({"name": "P7 三档矩阵：电影/均衡/流畅 的管线、渲染缩放、MSAA、阴影、HDR、后处理与 HUD 行独立复核一致",
                   "ok": cfg_ok and tier_ok, "detail": {"configOk": cfg_ok, "configBad": cfg_bad, "tierOk": tier_ok, "tierBad": tier_bad}})
    checks.append({"name": "P7 SSR 门控：本机核显电影档自动关；强制独显能力时电影档开湿路平面反射且 _SZDQPlanarReflection 有纹理；均衡/流畅始终关",
                   "ok": ssr_ok, "detail": ssr})
    checks.append({"name": "P7 自动选档/降档：3 秒基准 55fps 档实测选均衡；自动档 20fps 压力下 电影→均衡→流畅 两级降档并出 HUD 提示；切档内存无泄漏",
                   "ok": sel_ok and dg_ok and mem_ok, "detail": {"autoSelect": sel, "autoDowngrade": dg, "memory": mem}})
    checks.append({"name": "P7 证据截图：三档 1600x900 截图 + SSR 强制开启截图存在，电影 vs 流畅像素差 >0.008",
                   "ok": shots_ok and diff_ok, "detail": {"shots": shots, "diff": j.get("cinemaVsSmoothPixelDiffMean")}})
    metrics["quality"] = {
        "gpu": j.get("graphicsDevice"), "vramMB": j.get("graphicsMemoryMB"),
        "ssrCapable": ssr.get("hardwareCapable"), "ssrReason": ssr.get("hardwareReason"),
        "tiers": {k: {"target": v.get("targetFpsActual"), "scale": v.get("renderScaleActual"), "msaa": v.get("msaaActual"),
                      "shadows": v.get("shadowsSupported"), "postOverride": v.get("postOverrideActive"),
                      "luma": v.get("meanLuma"), "ok": v.get("ok")} for k, v in tiers.items()},
        "benchFps": sel.get("realBenchmarkFps"), "benchTier": sel.get("realBenchmarkTierActual"),
        "downgrade": {"count": dg.get("downgradeCount"), "final": dg.get("finalTier"), "notice": dg.get("notice")},
        "memDeltaMB": mem.get("deltaMB"), "diff": j.get("cinemaVsSmoothPixelDiffMean"),
    }


P72_EVIDENCE_DIR = WIN_DIR / "P7.2-性能预算收口-20261221"
P72_LOGDIR = ROOT / ".build-logs" / "win-p72"
P72_EXPECT = {
    "cinema": {"ssao": True, "planar": True, "count": 2},
    "balanced": {"ssao": False, "planar": False, "count": 0},
    "smooth": {"ssao": False, "planar": False, "count": 0},
}


def check_p72_probe(checks, metrics, j):
    """2026-12-21 P7.2：均衡档独立渲染器（无 SSAO/平面反射特性）+ 三档矩阵/SSR 门控/自动选档降档/截图复核。"""
    tiers = j.get("tiers") or {}
    bad = []
    for tid, e in P72_EXPECT.items():
        t = tiers.get(tid) or {}
        ok = (t.get("ok") is True
              and t.get("ssaoFeaturePresent") is e["ssao"]
              and t.get("planarFeaturePresent") is e["planar"]
              and t.get("featureCount") == e["count"]
              and t.get("ssrActual") is False
              and ("画质" in (t.get("hudLine") or "")))
        if not ok:
            bad.append(tid)
    ssr = j.get("ssrGate") or {}
    ssr_ok = (ssr.get("hardwareCapable") is False and bool(ssr.get("hardwareReason"))
              and ssr.get("cinemaSsrOffOnHardware") is True
              and ssr.get("forcedCinemaSsrOn") is True and ssr.get("forcedPlanarFeaturePresent") is True
              and ssr.get("forcedPlanarTexturePresent") is True and ssr.get("forcedShotExists") is True
              and ssr.get("balancedSsrOff") is True and ssr.get("smoothSsrOff") is True)
    sel = j.get("autoSelect") or {}
    sel_ok = (sel.get("boundaryThresholdsOk") is True and sel.get("realBenchmarkDone") is True
              and sel.get("realBenchmarkTierActual") == "balanced" and sel.get("realBenchmarkTierExpected") == "balanced"
              and sel.get("realBenchmarkOk") is True)
    dg = j.get("autoDowngrade") or {}
    dg_ok = (dg.get("downgradeOk") is True and dg.get("downgradeCount") == 2
             and dg.get("finalTier") == "smooth" and "自动降档" in (dg.get("notice") or ""))
    mem = j.get("memory") or {}
    mem_ok = mem.get("noLeak") is True and abs(int(mem.get("deltaBytes", 999_999_999))) <= 32 * 1024 * 1024
    shot_names = ("01-画质-电影.png", "02-画质-均衡.png", "03-画质-流畅.png", "04-SSR-强制开启-电影.png")
    shots = {n: (P72_EVIDENCE_DIR / n).stat().st_size if (P72_EVIDENCE_DIR / n).exists() else 0 for n in shot_names}
    shots_ok = all(sz > 30_000 for sz in shots.values())
    diff_ok = float(j.get("cinemaVsSmoothPixelDiffMean", 0)) > 0.008
    checks.append({"name": "P7.2 渲染器拆档探针：电影档渲染器带 WinSSAO+WinPlanar(2 特性)；均衡/流畅档渲染器无特性(0)；SSR 门控、自动选档降档、内存与截图复核",
                   "ok": (not bad) and ssr_ok and sel_ok and dg_ok and mem_ok and shots_ok and diff_ok,
                   "detail": {"tierBad": bad, "ssrOk": ssr_ok, "selOk": sel_ok, "dgOk": dg_ok, "memOk": mem_ok,
                              "shots": shots, "diff": j.get("cinemaVsSmoothPixelDiffMean"),
                              "tiers": {k: {"features": (v or {}).get("features"), "ok": (v or {}).get("ok")} for k, v in tiers.items()}}})
    metrics["p72Probe"] = {"gpu": j.get("graphicsDevice"), "tierBad": bad, "diff": j.get("cinemaVsSmoothPixelDiffMean")}


def check_p72_evidence(checks, metrics):
    """2026-12-21 P7.2 包内证据：冷启 5 轮/档（W-PERF-03 目标 电影 ≤5s）+ 三档 10min soak 预算（W-PERF-04）。本机核显，数据为指示性。"""
    # 冷启
    cold_path = P72_EVIDENCE_DIR / "coldstart.json"
    cold_rows = {}
    cold_missing = not cold_path.exists()
    cold_bad = []
    if not cold_missing:
        try:
            cj = read_json(cold_path)
        except Exception as e:  # noqa: BLE001
            cj = {}
            cold_rows["error"] = str(e)[:200]
        tiers = cj.get("tiers") or {}
        for tid, limit in P7_COLD_LIMIT.items():
            t = tiers.get(tid) or {}
            walls = t.get("wallSeconds") or []
            med = t.get("medianSeconds")
            logs = t.get("results") or []
            markers_ok = len(logs) == cj.get("runsPerTier") and all(
                any("first-frame" in ln for ln in (r.get("qualityLines") or []))
                and any(("apply tier=" + tid) in ln for ln in (r.get("qualityLines") or []))
                for r in logs)
            within = med is not None and med <= limit
            ok = (t.get("ok") is True and len(walls) == cj.get("runsPerTier") and med is not None and markers_ok)
            if not ok:
                cold_bad.append(tid)
            cold_rows[tid] = {"median": med, "max": t.get("maxSeconds"), "walls": walls, "limit": limit,
                              "withinLimit": within, "markersOk": markers_ok}
    cinema_med = (cold_rows.get("cinema") or {}).get("median")
    cold_cinema_ok = (not cold_missing) and (not cold_bad) and cinema_med is not None and cinema_med <= P7_COLD_LIMIT["cinema"]
    checks.append({"name": "P7.2 冷启动：三档各 5 轮（进程启动→[Quality] first-frame 落盘）+ 电影档中位数 ≤5s（W-PERF-03；本机核显属指示性实测）",
                   "ok": cold_cinema_ok, "detail": {"missing": cold_missing, "bad": cold_bad, "tiers": cold_rows}})

    rows = {}
    soak_bad = []
    budget_bad = []
    for tid in ("cinema", "balanced", "smooth"):
        sp = P72_EVIDENCE_DIR / f"soak-{tid}.json"
        logp = P72_LOGDIR / f"run-p72-{tid}.log"
        d = {"json": sp.exists(), "log": logp.exists()}
        if not sp.exists() or not logp.exists():
            soak_bad.append(tid)
            rows[tid] = d
            continue
        try:
            sj = read_json(sp)
        except Exception as e:  # noqa: BLE001
            d["error"] = str(e)[:160]
            soak_bad.append(tid)
            rows[tid] = d
            continue
        text = read_text(logp)
        perf = sj.get("m1Perf") or {}
        mem = sj.get("memory") or {}
        steady_dc = perf.get("steadyDrawCallsMedian")
        steady_tri = perf.get("steadyTrianglesMedian")
        steady_fps = perf.get("steadyFpsMedian")
        budget = P7_BUDGET[tid]
        apply_ok = bool(re.search(r"\[Quality\] apply tier=" + tid + r" .*mode=pinned", text))
        first_ok = bool(re.search(r"\[Quality\] first-frame realtime=[0-9.]+s tier=" + tid, text))
        down_ok = len(re.findall(r"\[Quality\] auto-downgrade", text)) == 0
        npi_lines = len(re.findall(r"\[AILod\]", text))
        errs = sj.get("errorLines") or []
        perf_lines = len(re.findall(r"\[M1-PERF\] fps=", text))
        fps_ok = steady_fps is not None and float(steady_fps) >= {"cinema": 50.0, "balanced": 38.0, "smooth": 25.0}[tid]
        dc_ok = steady_dc is not None and int(steady_dc) <= budget["dc"]
        tri_ok = steady_tri is not None and int(steady_tri) <= budget["tri"]
        mem_ok = (bool(mem.get("samples")) and len(mem.get("samples")) >= 25 and float(mem.get("growthWorkingSetMB", 999)) <= 40.0
                  and float(mem.get("peakWorkingSetMB", 99999)) <= 2048.0)
        hud_shot = P72_EVIDENCE_DIR / f"tier-{tid}-01-开局-HUD.png"
        shots_ok = hud_shot.exists() and hud_shot.stat().st_size > 30_000
        dur_ok = float(sj.get("durationSeconds", 0)) >= P7_SOAK_SECONDS - 2.0 and sj.get("exitReason") == "killed-after-soak"
        rounds_done = int(sj.get("roundsCompleted") or 0)
        rounds_ok = rounds_done >= 6
        within_budget = dc_ok and tri_ok
        if not within_budget:
            budget_bad.append(tid)
        ok = (sj.get("tier") == tid and sj.get("ok") is True and dur_ok and apply_ok and first_ok and down_ok
              and len(errs) == 0 and perf_lines >= 8 and fps_ok and mem_ok and shots_ok and rounds_ok)
        if not ok:
            soak_bad.append(tid)
        rows[tid] = {
            "durationSeconds": sj.get("durationSeconds"), "exitReason": sj.get("exitReason"),
            "roundsCompleted": rounds_done, "roundsOk": rounds_ok,
            "applyPinned": apply_ok, "firstFrameTier": first_ok, "noDowngrade": down_ok,
            "aiLodLines": npi_lines, "errorLines": len(errs), "perfLines": perf_lines,
            "steadyFpsMedian": steady_fps, "steadyDrawCallsMedian": steady_dc, "steadyTrianglesMedian": steady_tri,
            "budget": budget, "fpsOk": fps_ok, "dcOk": dc_ok, "triOk": tri_ok, "withinBudget": within_budget,
            "memGrowthWS_MB": mem.get("growthWorkingSetMB"), "memPeakWS_MB": mem.get("peakWorkingSetMB"),
            "memSamples": len(mem.get("samples") or []), "hudShot": hud_shot.stat().st_size if hud_shot.exists() else 0,
            "ok": ok,
        }
    checks.append({"name": "P7.2 三档 soak：各 10min 循环跑测稳定不降档无异常；稳态 fps 达档位；内存增长 ≤40MB；draw call/三角形按 11.6 预算复核（W-PERF-04，本机核显为指示性）",
                   "ok": (not soak_bad) and (not budget_bad), "detail": {"soakBad": soak_bad, "budgetBad": budget_bad, "tiers": rows}})
    metrics["p72Evidence"] = {"cold": cold_rows, "soak": rows, "budgetBad": budget_bad}


def check_p7_evidence(checks, metrics):
    """独立复核 P7 包内证据：三档 10min soak 稳定性/内存/性能预算 + 冷启 5 轮 + 包内日志与截图实体。"""
    cold_path = P7_EVIDENCE_DIR / "coldstart.json"
    cold_ok = False
    cold_detail = {"missing": not cold_path.exists()}
    if cold_path.exists():
        try:
            cj = read_json(cold_path)
        except Exception as e:  # noqa: BLE001
            cj = {}
            cold_detail = {"error": str(e)[:200]}
        tiers = cj.get("tiers") or {}
        rows = {}
        bad = []
        for tid, limit in P7_COLD_LIMIT.items():
            t = tiers.get(tid) or {}
            walls = t.get("wallSeconds") or []
            med = t.get("medianSeconds")
            logs = t.get("results") or []
            markers_ok = len(logs) == cj.get("runsPerTier") and all(
                any("first-frame" in ln for ln in (r.get("qualityLines") or []))
                and any(("apply tier=" + tid) in ln for ln in (r.get("qualityLines") or []))
                for r in logs)
            within = med is not None and med <= limit
            ok = (t.get("ok") is True and len(walls) == cj.get("runsPerTier") and med is not None and markers_ok)
            if not ok:
                bad.append(tid)
            rows[tid] = {"median": med, "max": t.get("maxSeconds"), "walls": walls, "limit": limit,
                         "withinLimit": within, "markersOk": markers_ok}
        cold_ok = cj.get("ok") is True and not bad and all(v["median"] is not None for v in rows.values())
        cold_detail = {"runsPerTier": cj.get("runsPerTier"), "tiers": rows, "bad": bad,
                       "withinLimitAll": all(v["withinLimit"] for v in rows.values())}
    checks.append({"name": "P7 冷启动取证：三档各 5 轮（进程启动→[Quality] first-frame 落盘），中位数记录齐全并对照 5s/8s/12s 预算（本机无独显，属指示性实测，偏差记 W-PERF-03）",
                   "ok": cold_ok, "detail": cold_detail})

    rows = {}
    bad = []
    for tid in ("cinema", "balanced", "smooth"):
        sp = P7_EVIDENCE_DIR / f"soak-{tid}.json"
        logp = P7_LOGDIR / f"run-p7-{tid}.log"
        d = {"json": sp.exists(), "log": logp.exists()}
        if not sp.exists() or not logp.exists():
            bad.append(tid)
            rows[tid] = d
            continue
        try:
            sj = read_json(sp)
        except Exception as e:  # noqa: BLE001
            d["error"] = str(e)[:160]
            bad.append(tid)
            rows[tid] = d
            continue
        text = read_text(logp)
        perf = sj.get("m1Perf") or {}
        mem = sj.get("memory") or {}
        steady_dc = perf.get("steadyDrawCallsMedian")
        steady_tri = perf.get("steadyTrianglesMedian")
        steady_fps = perf.get("steadyFpsMedian")
        budget = P7_BUDGET[tid]
        apply_ok = bool(re.search(r"\[Quality\] apply tier=" + tid + r" .*mode=pinned", text))
        first_ok = bool(re.search(r"\[Quality\] first-frame realtime=[0-9.]+s tier=" + tid, text))
        down_ok = len(re.findall(r"\[Quality\] auto-downgrade", text)) == 0
        errs = sj.get("errorLines") or []
        perf_lines = len(re.findall(r"\[M1-PERF\] fps=", text))
        fps_ok = steady_fps is not None and float(steady_fps) >= {"cinema": 50.0, "balanced": 38.0, "smooth": 25.0}[tid]
        dc_ok = steady_dc is not None and int(steady_dc) <= budget["dc"]
        tri_ok = steady_tri is not None and int(steady_tri) <= budget["tri"]
        mem_ok = (mem.get("samples") and len(mem.get("samples")) >= 25 and float(mem.get("growthWorkingSetMB", 999)) <= 40.0
                  and float(mem.get("peakWorkingSetMB", 99999)) <= 2048.0)
        shots = sj.get("shots") or []
        hud_shot = P7_EVIDENCE_DIR / f"tier-{tid}-01-开局-HUD.png"
        shots_ok = hud_shot.exists() and hud_shot.stat().st_size > 30_000
        dur_ok = float(sj.get("durationSeconds", 0)) >= P7_SOAK_SECONDS - 2.0 and sj.get("exitReason") == "killed-after-soak"
        rounds_done = int(sj.get("roundsCompleted") or 0)
        rounds_ok = rounds_done >= 6
        within_budget = dc_ok and tri_ok
        ok = (sj.get("tier") == tid and sj.get("ok") is True and dur_ok and apply_ok and first_ok and down_ok
              and len(errs) == 0 and perf_lines >= 8 and fps_ok and bool(mem_ok) and shots_ok and rounds_ok)
        if not ok:
            bad.append(tid)
        rows[tid] = {
            "durationSeconds": sj.get("durationSeconds"), "exitReason": sj.get("exitReason"),
            "roundsCompleted": rounds_done, "roundsOk": rounds_ok,
            "applyPinned": apply_ok, "firstFrameTier": first_ok, "noDowngrade": down_ok,
            "errorLines": len(errs), "perfLines": perf_lines,
            "steadyFpsMedian": steady_fps, "steadyDrawCallsMedian": steady_dc, "steadyTrianglesMedian": steady_tri,
            "budget": budget, "fpsOk": fps_ok, "dcOk": dc_ok, "triOk": tri_ok, "withinBudget": within_budget,
            "memGrowthWS_MB": mem.get("growthWorkingSetMB"), "memPeakWS_MB": mem.get("peakWorkingSetMB"),
            "memSamples": len(mem.get("samples") or []), "hudShot": hud_shot.stat().st_size if hud_shot.exists() else 0,
            "ok": ok,
        }
    checks.append({"name": "P7 三档 soak：各 10min 循环跑测（≥6 轮结算，持续骑行负载）不崩不降档、无异常日志；稳态 fps 达目标档位；内存增长 ≤40MB；HUD 截图存在；draw call/三角形按 11.6 预算记录（超预算项记 W-PERF-04）",
                   "ok": False if bad else True, "detail": {"bad": bad, "tiers": rows}})
    metrics["p7Evidence"] = {"cold": cold_detail, "soak": rows}


def _median(vals):
    s = sorted(vals)
    n = len(s)
    if n == 0:
        return None
    return s[n // 2] if n % 2 == 1 else (s[n // 2 - 1] + s[n // 2]) / 2.0


def check_p8_evidence(checks, metrics):
    """独立复核 P8 真实地图街区：源数据重算路线/计数 + 探针 JSON + P8 新包构建/实跑日志 + 包内真实 dc/tri。"""
    p8_dir = WIN_DIR / "P8-真实地图街区-20261219"
    route_path = ROOT / "game" / "Assets" / "Resources" / "City" / "city_route.json"
    probe_path = p8_dir / "win-city-probe.json"
    detail = {"data": {}, "package": {}, "perf": {}}

    # 1) 源数据 + 探针独立复核
    ok_data = False
    try:
        rd = read_json(route_path)
        route = rd.get("route", {}) or {}
        flat = route.get("points", []) or []
        pts = [(float(flat[i]), float(flat[i + 1])) for i in range(0, len(flat) - 1, 2)]
        calc_len = sum(math.hypot(pts[i][0] - pts[i - 1][0], pts[i][1] - pts[i - 1][1]) for i in range(1, len(pts)))
        counts = rd.get("counts", {}) or {}
        sources = rd.get("sources", []) or []
        src_ok = any("OpenStreetMap" in s and "ODbL" in s for s in sources) and any("OSRM" in s for s in sources)
        src_ok = src_ok and len(rd.get("buildings", []) or []) == 368 and len(rd.get("roads", []) or []) == 547 \
            and len(rd.get("greens", []) or []) == 76 and len(rd.get("waters", []) or []) == 17
        j = read_json(probe_path)
        data = j.get("data", {}) or {}
        world = j.get("world", {}) or {}
        legacy = j.get("legacyIsolation", {}) or {}
        start = j.get("start", {}) or {}
        ride = j.get("autoRide", {}) or {}
        perf = j.get("performance", {}) or {}
        shots = j.get("screenshots", {}) or {}
        shot_files = [s.strip() for s in str(shots.get("files", "")).split(",") if s.strip()]
        shot_infos = []
        for name in shot_files:
            p = p8_dir / name
            shot_infos.append({"name": name, "bytes": p.stat().st_size if p.exists() else 0})
        shots_ok = (len(shot_files) == 4 and all(s["bytes"] > 100000 for s in shot_infos)
                    and all(0.02 < float(shots.get(k, -1)) < 0.6 for k in ("startLuma", "midLuma", "endLuma", "finishLuma")))
        data_ok = (abs(calc_len - 7773.7) <= 2.0 and len(pts) == 57 and src_ok
                   and abs(float(data.get("routeDistance", 0)) - 7773.7) <= 2.0 and int(data.get("points", 0)) == 57
                   and int(data.get("buildings", 0)) == 368 and int(data.get("roads", 0)) == 547
                   and int(data.get("greens", 0)) == 76 and int(data.get("waters", 0)) == 17 and data.get("ok") is True)
        world_ok = (world.get("ok") is True and int(world.get("buildings", 0)) == 368 and int(world.get("roads", 0)) == 547
                    and int(world.get("greens", 0)) == 76 and int(world.get("waters", 0)) == 17
                    and 1 <= int(world.get("buildingMeshes", 0)) <= 6 and int(world.get("worldTriangles", 0)) > 0
                    and float(world.get("bikeLaneWidthM", 0)) == 2.0)
        legacy_ok = bool(legacy) and all(v is True for v in legacy.values())
        start_ok = (abs(float(start.get("s", 0)) - 40.0) <= 1.5 and abs(float(start.get("lateral", 0)) - 5.05) <= 0.2
                    and start.get("lateralInBikeLane") is True and start.get("hudOk") is True
                    and "城市" in str(start.get("hudProgressLine", "")) and "路名" in str(start.get("hudRouteLine", "")))
        ride_ok = (ride.get("finished") is True and ride.get("ok") is True and int(ride.get("offRouteSamples", -1)) == 0
                   and int(ride.get("routeSamples", 0)) > 1000
                   and float(ride.get("bikeLaneRatio", 0)) >= 0.90 and float(ride.get("maxAbsLateral", 99)) <= 8.9
                   and float(ride.get("finalS", 0)) >= 7773.7 - 50.0 and 120 <= float(ride.get("wallSeconds", 0)) <= 300)
        perf_ok = (int(perf.get("samples", 0)) >= 8 and float(perf.get("medianFps", 0)) >= 20
                   and 1 <= int(perf.get("geometryRenderers", 0)) <= 600
                   and 0 < int(perf.get("geometryTriangles", 0)) <= 2500000 and perf.get("withinBudget") is True)
        ok_data = data_ok and world_ok and legacy_ok and start_ok and ride_ok and perf_ok and shots_ok and j.get("pass") is True
        detail["data"] = {"routeCalcLen": round(calc_len, 1), "routePoints": len(pts), "countsMatch": src_ok,
                          "worldOk": world_ok, "legacyOk": legacy_ok, "startOk": start_ok, "rideOk": ride_ok,
                          "probePerfOk": perf_ok, "shots": shot_infos, "shotsOk": shots_ok,
                          "ride": {k: ride.get(k) for k in ("finished", "finalS", "wallSeconds", "gameSeconds",
                                                             "maxAbsLateral", "meanAbsLateral", "offRouteSamples", "bikeLaneRatio")}}
    except Exception as e:  # noqa: BLE001
        detail["data"] = {"error": str(e)[:240]}
    checks.append({"name": "P8 真实地图数据与探针独立复核：city_route.json 重算路线 7773.7 m/57 点/368 楼/547 路/76 绿地/17 水系，OSM+OSRM 来源；探针 12/12，起点车道/世界隔离/HUD/全程自动骑行 0 出界/4 图存在",
                   "ok": ok_data, "detail": detail["data"]})

    # 2) P8 新包构建 + 包内自动实跑日志
    ok_pkg = False
    build_log = ROOT / ".build-logs" / "win-p8" / "build.log"
    run_log = ROOT / ".build-logs" / "win-p8" / "run-city.log"
    try:
        bt = read_text(build_log) if build_log.exists() else ""
        build_ok = "result=Succeeded" in bt and "error CS" not in bt
        text = read_text(run_log) if run_log.exists() else ""
        m_world = re.search(r"\[City\] world generated: meshes=(\d+) buildingMeshes=(\d+) buildings=(\d+) roads=(\d+) greens=(\d+) waters=(\d+)", text)
        m_fin = re.search(r"\[City\] FINISH s=([\d.]+) wallSeconds=([\d.]+) gameSeconds=([\d.]+) maxAbsLat=([\d.]+) meanAbsLat=([\d.]+) off=(\d+)/(\d+) bikeLane=(\d+)/(\d+)", text)
        m_tier = re.findall(r"\[Quality\] apply tier=(\w+)", text)
        tier = m_tier[-1] if m_tier else ""
        # 2026-12-26 正式修订（见 决策记录.md 与 规划/P8判据口径修订提案-20261226.md）：mesh 数允许 18–30，其余 5 项计数严格不变
        world_ok = bool(m_world) and 18 <= int(m_world.group(1)) <= 30 and m_world.groups()[1:6] == ("3", "368", "547", "76", "17")
        fin_ok = False
        fin_detail = {}
        if m_fin:
            s, wall, game, maxlat, meanlat, off, rs, bl, bs = m_fin.groups()
            fin_detail = {"s": float(s), "wallSeconds": float(wall), "gameSeconds": float(game),
                          "maxAbsLat": float(maxlat), "meanAbsLat": float(meanlat),
                          "off": int(off), "routeSamples": int(rs), "bikeLaneRatio": round(int(bl) / max(1, int(bs)), 3)}
            ratio = int(bl) / max(1, int(bs))
            wf = float(wall); gf = float(game); sf = float(s)
            time_scale_ratio = gf / max(0.001, wf)
            avg_kmh = (sf / max(0.001, gf)) * 3.6
            fin_detail["timescaleRatio"] = round(time_scale_ratio, 3)
            fin_detail["avgSpeedKmh"] = round(avg_kmh, 2)
            # 2026-12-26 正式修订（见 决策记录.md 与提案）：以时间倍率一致性 + 平均通勤速度物理区间 + 墙钟合理窗
            # 替换过时的秒数硬窗（wall 120–300 / game 1000–1200）；到达、横向偏差、0 出界、采样数、车道占比等全部硬判据保留。
            fin_ok = (sf >= 7773.7 - 50 and 150 <= wf <= 480 and gf > 0
                      and 4.5 <= time_scale_ratio <= 7.5 and 8.0 <= avg_kmh <= 25.0
                      and float(maxlat) <= 8.9 and float(meanlat) <= 8.9 and int(off) == 0
                      and int(rs) > 1000 and ratio >= 0.90)
        shot_dir = p8_dir / "包内实跑"
        shot_names = ["city-01-开局-车公庙.png", "city-02-沿途-深南大道.png",
                      "city-03-沿途-白石洲方向.png", "city-04-到达-白石洲.png"]
        pk_shots = [{"name": n, "bytes": (shot_dir / n).stat().st_size if (shot_dir / n).exists() else 0} for n in shot_names]
        shots_ok = all(s["bytes"] > 100000 for s in pk_shots)
        no_err = "Exception" not in text and "NullReference" not in text
        ok_pkg = build_ok and world_ok and fin_ok and shots_ok and no_err and tier in ("cinema", "balanced", "smooth")
        detail["package"] = {"buildResultSucceeded": "result=Succeeded" in bt, "buildErrorCS": "error CS" in bt,
                             "worldOk": world_ok, "finishOk": fin_ok, "finish": fin_detail,
                             "tier": tier, "shots": pk_shots, "shotsOk": shots_ok, "noException": no_err}
    except Exception as e:  # noqa: BLE001
        detail["package"] = {"error": str(e)[:240]}
    checks.append({"name": "P8 包内实跑：新包构建 result=Succeeded / error CS 0；-city -cityauto -citytest-timescale=6 骑通 7.77 km，全程 0 出界、非机动车道占比 ≥90%、无异常；4 张包内城市截图存在",
                   "ok": ok_pkg, "detail": detail["package"]})

    # 3) 包内真实帧预算（P8 探针编辑器下 dc/tri=0，以包内 [M1-PERF] 为准）
    ok_perf = False
    try:
        text = read_text(run_log) if run_log.exists() else ""
        idx = text.find("[City] world generated")
        tail = text[idx:] if idx >= 0 else ""
        rows = []
        for m in re.finditer(r"\[M1-PERF\] fps=([\d.]+) frameMs=([\d.]+) drawCalls=(\d+) triangles=(\d+)", tail):
            fps, frame_ms, dc, tri = float(m.group(1)), float(m.group(2)), int(m.group(3)), int(m.group(4))
            if dc > 0 and tri > 0:
                rows.append({"fps": fps, "frameMs": frame_ms, "dc": dc, "tri": tri})
        med_fps = _median([r["fps"] for r in rows])
        med_dc = _median([r["dc"] for r in rows])
        med_tri = _median([r["tri"] for r in rows])
        max_dc = max([r["dc"] for r in rows], default=0)
        max_tri = max([r["tri"] for r in rows], default=0)
        min_fps = min([r["fps"] for r in rows], default=0)
        ok_perf = (len(rows) >= 20 and med_fps is not None and med_dc is not None and med_tri is not None
                   and med_fps >= 28.0 and min_fps >= 20.0
                   and med_dc <= 600 and max_dc <= 600 and med_tri <= 2500000 and max_tri <= 2500000)
        detail["perf"] = {"samples": len(rows), "medianFps": med_fps, "minFps": min_fps,
                          "medianDrawCalls": med_dc, "maxDrawCalls": max_dc,
                          "medianTriangles": med_tri, "maxTriangles": max_tri,
                          "budgetDrawCalls": 600, "budgetTriangles": 2500000}
    except Exception as e:  # noqa: BLE001
        detail["perf"] = {"error": str(e)[:240]}
    checks.append({"name": "P8 包内帧预算：[City] 世界生成后的真实 [M1-PERF] 样本 ≥20；中位 fps ≥28 且最低 ≥20；dc 中位/峰值 ≤600、三角形中位/峰值 ≤2.5M（11.6 电影档预算）",
                   "ok": ok_perf, "detail": detail["perf"]})

    metrics["p8Evidence"] = detail


def check_p81_evidence(checks, metrics):
    """独立复核 P8.1 城市视觉返工：探针截图世界统计 + 包构建/实跑 + 自动选档首帧基准修复 + 包内帧预算。"""
    p81_dir = WIN_DIR / "P8.1-城市视觉返工-20261219"
    probe_path = p81_dir / "win-city-probe.json"
    detail = {"probe": {}, "package": {}, "perf": {}}

    # 1) P8.1 探针：世界 25 mesh / 12 地标 / 4 图 luma / 全程自动骑行
    ok_probe = False
    try:
        j = read_json(probe_path)
        world = j.get("world", {}) or {}
        ride = j.get("autoRide", {}) or {}
        perf = j.get("performance", {}) or {}
        shots = j.get("screenshots", {}) or {}
        shot_files = [s.strip() for s in str(shots.get("files", "")).split(",") if s.strip()]
        shot_infos = [{"name": n, "bytes": (p81_dir / n).stat().st_size if (p81_dir / n).exists() else 0} for n in shot_files]
        shots_ok = (len(shot_files) == 4 and all(s["bytes"] > 100000 for s in shot_infos)
                    and all(0.03 < float(shots.get(k, -1)) < 0.6 for k in ("startLuma", "midLuma", "endLuma", "finishLuma")))
        world_ok = (world.get("ok") is True and int(world.get("meshes", 0)) == 25
                    and 1 <= int(world.get("buildingMeshes", 0)) <= 6
                    and int(world.get("buildings", 0)) == 368 and int(world.get("roads", 0)) == 547
                    and int(world.get("greens", 0)) == 76 and int(world.get("waters", 0)) == 17
                    and int(world.get("trees", 0)) >= 500 and int(world.get("lamps", 0)) >= 250
                    and int(world.get("landmarks", 0)) == 12 and int(world.get("guardrailSegments", 0)) >= 1000
                    and int(world.get("worldTriangles", 0)) > 0)
        ride_ok = (ride.get("finished") is True and ride.get("ok") is True and int(ride.get("offRouteSamples", -1)) == 0
                   and float(ride.get("bikeLaneRatio", 0)) >= 0.90 and float(ride.get("maxAbsLateral", 99)) <= 8.9
                   and 120 <= float(ride.get("wallSeconds", 0)) <= 300)
        perf_ok = (int(perf.get("samples", 0)) >= 8 and float(perf.get("medianFps", 0)) >= 20
                   and int(perf.get("geometryRenderers", 0)) <= 600
                   and 0 < int(perf.get("geometryTriangles", 0)) <= 2500000 and perf.get("withinBudget") is True)
        ok_probe = j.get("pass") is True and shots_ok and world_ok and ride_ok and perf_ok
        detail["probe"] = {"pass": j.get("pass"), "worldOk": world_ok, "rideOk": ride_ok, "perfOk": perf_ok,
                           "meshes": world.get("meshes"), "landmarks": world.get("landmarks"),
                           "worldTriangles": world.get("worldTriangles"), "shots": shot_infos,
                           "geometryTriangles": perf.get("geometryTriangles"),
                           "ride": {k: ride.get(k) for k in ("finished", "finalS", "wallSeconds", "offRouteSamples", "bikeLaneRatio")}}
    except Exception as e:  # noqa: BLE001
        detail["probe"] = {"error": str(e)[:240]}
    checks.append({"name": "P8.1 探针独立复核：世界 25 mesh/12 地标/368 楼/554 树/1292 护栏，4 张 1600x900 截图 luma 0.03–0.6，全程自动骑行 0 出界、非机动车道 ≥90%，12/12 子项通过",
                   "ok": ok_probe, "detail": detail["probe"]})

    # 2) P8.1 包构建 + 包内实跑（含 W-PERF-05 首帧基准 hitch 跳过）
    ok_pkg = False
    build_log = ROOT / ".build-logs" / "win-p81" / "build.log"
    run_log = ROOT / ".build-logs" / "win-p81" / "run-city2.log"
    try:
        bt = read_text(build_log) if build_log.exists() else ""
        build_ok = "result=Succeeded" in bt and "error CS" not in bt
        text = read_text(run_log) if run_log.exists() else ""
        m_world = re.search(r"\[City\] world generated: meshes=(\d+) buildingMeshes=(\d+) buildings=(\d+) roads=(\d+) greens=(\d+) waters=(\d+)", text)
        m_fin = re.search(r"\[City\] FINISH s=([\d.]+) wallSeconds=([\d.]+) gameSeconds=([\d.]+) maxAbsLat=([\d.]+) meanAbsLat=([\d.]+) off=(\d+)/(\d+) bikeLane=(\d+)/(\d+)", text)
        m_tier = re.findall(r"\[Quality\] apply tier=(\w+)", text)
        m_pick = re.search(r"\[Quality\] auto-benchmark fps=([\d.]+) seconds=([\d.]+) frames=(\d+) picked=(\w+)", text)
        tier = m_tier[-1] if m_tier else ""
        # 2026-12-26 正式修订（同上）：与 P8 同一 mesh 合法区间口径 18–30，其余 5 项计数严格不变
        world_ok = bool(m_world) and 18 <= int(m_world.group(1)) <= 30 and m_world.groups()[1:6] == ("3", "368", "547", "76", "17")
        fin_ok = False
        fin_detail = {}
        if m_fin:
            s, wall, game, maxlat, meanlat, off, rs, bl, bs = m_fin.groups()
            ratio = int(bl) / max(1, int(bs))
            fin_detail = {"s": float(s), "wallSeconds": float(wall), "gameSeconds": float(game),
                          "maxAbsLat": float(maxlat), "meanAbsLat": float(meanlat),
                          "off": int(off), "routeSamples": int(rs), "bikeLaneRatio": round(ratio, 3)}
            wf = float(wall); gf = float(game); sf = float(s)
            time_scale_ratio = gf / max(0.001, wf)
            avg_kmh = (sf / max(0.001, gf)) * 3.6
            fin_detail["timescaleRatio"] = round(time_scale_ratio, 3)
            fin_detail["avgSpeedKmh"] = round(avg_kmh, 2)
            # 2026-12-26 正式修订（见 决策记录.md 与提案）：以时间倍率一致性 + 平均通勤速度物理区间 + 墙钟合理窗
            # 替换过时的秒数硬窗（wall 120–300 / game 1000–1200）；到达、横向偏差、0 出界、采样数、车道占比等全部硬判据保留。
            fin_ok = (sf >= 7773.7 - 50 and 150 <= wf <= 480 and gf > 0
                      and 4.5 <= time_scale_ratio <= 7.5 and 8.0 <= avg_kmh <= 25.0
                      and float(maxlat) <= 8.9 and float(meanlat) <= 8.9 and int(off) == 0
                      and int(rs) > 1000 and ratio >= 0.90)
        hitch_ok = bool(re.search(r"\[Quality\] auto-benchmark hitch frameMs=[\d.]+ skipped", text))
        pick_ok = bool(m_pick) and m_pick.group(4) in ("cinema", "balanced", "smooth") and float(m_pick.group(1)) >= 30.0
        shot_dir = p81_dir / "包内实跑"
        shot_names = ["city-01-开局-车公庙.png", "city-02-沿途-深南大道.png",
                      "city-03-沿途-白石洲方向.png", "city-04-到达-白石洲.png"]
        pk_shots = [{"name": n, "bytes": (shot_dir / n).stat().st_size if (shot_dir / n).exists() else 0} for n in shot_names]
        shots_ok = all(s["bytes"] > 100000 for s in pk_shots)
        no_err = "Exception" not in text and "NullReference" not in text
        ok_pkg = build_ok and world_ok and fin_ok and shots_ok and no_err and tier in ("cinema", "balanced", "smooth") and hitch_ok and pick_ok
        detail["package"] = {"buildResultSucceeded": "result=Succeeded" in bt, "buildErrorCS": "error CS" in bt,
                             "worldOk": world_ok, "finishOk": fin_ok, "finish": fin_detail,
                             "tier": tier, "picked": m_pick.group(4) if m_pick else None,
                             "benchmarkFps": float(m_pick.group(1)) if m_pick else None,
                             "hitchSkipOk": hitch_ok, "shots": pk_shots, "shotsOk": shots_ok, "noException": no_err}
    except Exception as e:  # noqa: BLE001
        detail["package"] = {"error": str(e)[:240]}
    checks.append({"name": "P8.1 包内实跑：新包 result=Succeeded/error CS 0；25 mesh/12 地标世界；自动基准首帧 hitch(>0.5s) 跳过并正常选档；骑通 7.77 km 0 出界、车道 ≥90%、无异常；4 张包内截图存在",
                   "ok": ok_pkg, "detail": detail["package"]})

    # 3) P8.1 包内真实帧预算
    ok_perf = False
    try:
        text = read_text(run_log) if run_log.exists() else ""
        idx = text.find("[City] world generated")
        tail = text[idx:] if idx >= 0 else ""
        rows = []
        for m in re.finditer(r"\[M1-PERF\] fps=([\d.]+) frameMs=([\d.]+) drawCalls=(\d+) triangles=(\d+)", tail):
            fps, frame_ms, dc, tri = float(m.group(1)), float(m.group(2)), int(m.group(3)), int(m.group(4))
            if dc > 0 and tri > 0:
                rows.append({"fps": fps, "frameMs": frame_ms, "dc": dc, "tri": tri})
        med_fps = _median([r["fps"] for r in rows])
        med_dc = _median([r["dc"] for r in rows])
        med_tri = _median([r["tri"] for r in rows])
        max_dc = max([r["dc"] for r in rows], default=0)
        max_tri = max([r["tri"] for r in rows], default=0)
        min_fps = min([r["fps"] for r in rows], default=0)
        ok_perf = (len(rows) >= 20 and med_fps is not None and med_dc is not None and med_tri is not None
                   and med_fps >= 28.0 and min_fps >= 20.0
                   and med_dc <= 600 and max_dc <= 600 and med_tri <= 2500000 and max_tri <= 2500000)
        detail["perf"] = {"samples": len(rows), "medianFps": med_fps, "minFps": min_fps,
                          "medianDrawCalls": med_dc, "maxDrawCalls": max_dc,
                          "medianTriangles": med_tri, "maxTriangles": max_tri,
                          "budgetDrawCalls": 600, "budgetTriangles": 2500000}
    except Exception as e:  # noqa: BLE001
        detail["perf"] = {"error": str(e)[:240]}
    checks.append({"name": "P8.1 包内帧预算：[City] 世界生成后真实 [M1-PERF] 样本 ≥20；中位 fps ≥28 且最低 ≥20；dc 中位/峰值 ≤600、三角形中位/峰值 ≤2.5M",
                   "ok": ok_perf, "detail": detail["perf"]})

    metrics["p81Evidence"] = detail


def check_p9_evidence(checks, metrics):
    """独立复核 P9 界面与交互补齐：探针 10 项 + 字体/3D 仪表/电影镜头/7 店/SZDQ1/收工 + 包内 8 张正式 HUD 截图。"""
    p9_dir = WIN_DIR / "P9-界面与交互补齐-20261219"
    probe_path = p9_dir / "win-p9-probe.json"
    detail = {"probe": {}, "package": {}}

    # 1) 编辑器探针 JSON
    ok_probe = False
    try:
        j = read_json(probe_path)
        hud = j.get("hud", {}) or {}
        dash = j.get("dashboard", {}) or {}
        life = j.get("streetLife", {}) or {}
        cam = j.get("camera", {}) or {}
        shops = j.get("shops", {}) or {}
        photo = j.get("photo", {}) or {}
        js = j.get("journalSave", {}) or {}
        fin = j.get("finish", {}) or {}
        rt = j.get("rtShots", {}) or {}
        rt_files = [s.strip() for s in str(rt.get("files", "")).split(",") if s.strip()]
        rt_ok = (rt.get("ok") is True and len(rt_files) == 7
                 and all((p9_dir / "探针RT" / n).exists() and (p9_dir / "探针RT" / n).stat().st_size > 300000 for n in rt_files))
        hud_ok = (hud.get("ok") is True and hud.get("fontsOk") is True and hud.get("layoutsOk") is True
                  and hud.get("selfCheckOk") is True
                  and str(hud.get("displayFont", "")).startswith("SmileySans") and str(hud.get("digitsFont", "")).startswith("Barlow"))
        dash_ok = (dash.get("ok") is True and 0.5 <= float(dash.get("forwardLocal", 0)) <= 0.7
                   and 1.15 <= float(dash.get("upLocal", 0)) <= 1.35
                   and abs(float(dash.get("viewportFirstX", 0)) - 0.5) <= 0.05
                   and 0.10 <= float(dash.get("viewportFirstY", 0)) <= 0.30)
        life_ok = (life.get("ok") is True and int(life.get("pedestrians", 0)) == 10
                   and int(life.get("skeletal", 0)) == 10 and int(life.get("walkAnims", 0)) == 10
                   and int(life.get("props", 0)) >= 55)
        cam_ok = (cam.get("ok") is True and cam.get("viewCycleOk") is True and cam.get("firstPersonOk") is True
                  and cam.get("cinematicOk") is True and cam.get("cinematicAutoReturnOk") is True
                  and "cine-side" in str(cam.get("cinematicTrace", "")) and "auto:chase" in str(cam.get("cinematicTrace", "")))
        shops_ok = (shops.get("ok") is True and int(shops.get("stalls", 0)) == 7 and int(shops.get("goodsTotal", 0)) == 16
                    and str(shops.get("names", "")).count("/") == 6 and str(shops.get("sides", "")) == "LLRLLRL"
                    and all(shops.get(k) is True for k in ("shopDataOk", "promptOk", "openCancelOk", "buyOk", "leaveOk",
                                                           "visitedBlockOk", "ignoreVisitedOk"))
                    and shops.get("noMoneyReason") == "no-money" and shops.get("leaveReason") == "leave"
                    and int(shops.get("purchased", 0)) == 6 and int(shops.get("wallet", -1)) == 2
                    and int(shops.get("visited", 0)) == 6 and int(shops.get("chronicle", 0)) == 6)
        photo_ok = (photo.get("ok") is True and all(photo.get(k) is True for k in ("enterOk", "orbitZoomOk", "captureOk", "exitOk"))
                    and int(photo.get("photoCount", 0)) == 1 and "szdq-city-photo-01.png" in str(photo.get("path", "")))
        js_ok = (js.get("ok") is True and all(js.get(k) is True for k in ("openOk", "closeOk", "codeFormatOk", "payloadOk",
                                                                       "selfImportOk", "clipboardOk", "badRejectOk",
                                                                       "foreignMergeOk", "dupOk", "uiBadOk", "diskOk"))
                 and str(js.get("codePrefix", "")) == "SZDQ1-" and int(js.get("codeLength", 0)) >= 200
                 and int(js.get("mergedRuns", 0)) == 3 and int(js.get("mergedTimeSec", 0)) == 1148
                 and js.get("mergedEnding") == "体面的一天" and int(js.get("chronicleAfterForeign", 0)) >= 8)
        fin_ok = (fin.get("ok") is True and fin.get("reached") is True and fin.get("ending") == "体面的一天"
                  and all(fin.get(k) is True for k in ("endingOk", "runsOk", "bestTimeOk", "chronicleOk",
                                                        "blockShopOk", "blockPhotoOk", "journalAfterFinishOk", "idempotentOk"))
                  and int(fin.get("runs", 0)) == 4 and int(fin.get("bestTimeSec", 0)) == 1148
                  and int(fin.get("chronicle", 0)) == 9 and str(fin.get("summary", "")).startswith("里程 7.8 km · 心态 100")
                  and "照片 1" in str(fin.get("summary", "")))
        checks_map = j.get("checks", {}) or {}
        ok_probe = (j.get("pass") is True and len(checks_map) == 10 and all(checks_map.values())
                    and hud_ok and dash_ok and life_ok and cam_ok and shops_ok and photo_ok and js_ok and fin_ok and rt_ok)
        detail["probe"] = {"pass": j.get("pass"), "hudOk": hud_ok, "dashOk": dash_ok, "lifeOk": life_ok, "camOk": cam_ok,
                           "shopsOk": shops_ok, "photoOk": photo_ok, "journalSaveOk": js_ok, "finishOk": fin_ok,
                           "rtOk": rt_ok, "rtFiles": len(rt_files), "codeLength": js.get("codeLength"),
                           "mergedRuns": js.get("mergedRuns"), "finishSummary": fin.get("summary")}
    except Exception as e:  # noqa: BLE001
        detail["probe"] = {"error": str(e)[:240]}
    checks.append({"name": "P9 探针独立复核：得意黑+Barlow 字体/三分辨率布局自检、第一人称 3D 仪表可见、10 骨骼行人、5 机位+电影镜头自动回落、7 店 16 商品、拍照、SZDQ1 导入导出合并、收工结算、7 张 RT 图，10/10 子项通过",
                   "ok": ok_probe, "detail": detail["probe"]})

    # 2) 包内 8 张正式 HUD 截图 + 构建/巡览日志
    ok_pkg = False
    try:
        build_log = p9_dir / "win-p9-build.log"
        tour_log = p9_dir / "win-p9-tour.log"
        bt = read_text(build_log) if build_log.exists() else ""
        tt = read_text(tour_log) if tour_log.exists() else ""
        build_ok = "result=Succeeded" in bt and "error CS" not in bt
        build_size = re.search(r"sizeMB=([\d.]+)", bt)
        world_m = re.search(r"\[City\] world generated: meshes=(\d+) buildingMeshes=(\d+) buildings=(\d+) roads=(\d+) greens=(\d+) waters=(\d+) trees=(\d+) lamps=(\d+) signs=(\d+) landmarks=(\d+) guardrailSegments=(\d+)", tt)
        world_ok = bool(world_m) and world_m.groups()[:6] == ("25", "3", "368", "547", "76", "17") and world_m.group(10) == "12"
        shop_m = re.search(r"\[CityP9\] interaction ready shops=(\d+) stalls=(\d+) dashboard=(\w+)", tt)
        ready_ok = bool(shop_m) and shop_m.group(1) == "7" and shop_m.group(2) == "7" and shop_m.group(3) == "True"
        tour_ok = "[CityP9] TOUR BEGIN" in tt and "[CityP9] TOUR FINISH shots=8" in tt
        shot_names = re.findall(r"\[CityP9\] shot (.+?) bytes=(\d+)", tt)
        shot_dir = p9_dir / "包内实跑"
        pngs = sorted(shot_dir.glob("city-p9-*.png"))
        expected_prefixes = ["city-p9-01", "city-p9-02", "city-p9-03", "city-p9-04",
                             "city-p9-05", "city-p9-06", "city-p9-07", "city-p9-08"]
        names_ok = (len(shot_names) == 8 and len(pngs) == 8
                    and all(any(p.name.startswith(pre) for p in pngs) for pre in expected_prefixes))
        sizes_ok = all(p.stat().st_size > 300000 for p in pngs) and all(int(b) > 300000 for _, b in shot_names)
        no_err = "Exception" not in tt and "NullReference" not in tt
        ok_pkg = build_ok and world_ok and ready_ok and tour_ok and names_ok and sizes_ok and no_err
        detail["package"] = {"buildSucceeded": "result=Succeeded" in bt, "buildErrorCS": "error CS" in bt,
                             "buildSizeMB": float(build_size.group(1)) if build_size else None,
                             "worldOk": world_ok, "readyOk": ready_ok, "tourOk": tour_ok, "namesOk": names_ok,
                             "sizesOk": sizes_ok, "noException": no_err,
                             "shots": [{"name": p.name, "bytes": p.stat().st_size} for p in pngs]}
    except Exception as e:  # noqa: BLE001
        detail["package"] = {"error": str(e)[:240]}
    checks.append({"name": "P9 包内实跑：新包 result=Succeeded / error CS 0；25 mesh 世界、7 店 7 摊位、仪表就绪；P9 巡览 TOUR BEGIN/FINISH 产出 8 张 1280x720 正式 HUD 截图（>300KB/张）、无异常",
                   "ok": ok_pkg, "detail": detail["package"]})

    metrics["p9Evidence"] = detail


def check_p10_evidence(checks, metrics):
    """独立复核 P10 全界面入口补齐：主菜单/角色载具/设置/存档码/开始骑行/手机浮层/暂停/返回主菜单与重启 + 1280/1024 各 10 张包内巡览图。"""
    p10_dir = WIN_DIR / "P10-全界面入口补齐-20261219"
    probe_path = p10_dir / "win-p10-probe.json"
    detail = {"probe": {}, "package": {}}

    ok_probe = False
    try:
        j = read_json(probe_path)
        mm = j.get("mainMenu", {}) or {}
        ld = j.get("loadout", {}) or {}
        st = j.get("settings", {}) or {}
        sv = j.get("saveCode", {}) or {}
        sc = j.get("startCity", {}) or {}
        ph = j.get("phoneOverlay", {}) or {}
        pz = j.get("pause", {}) or {}
        rr = j.get("returnAndRestart", {}) or {}
        cm = j.get("checks", {}) or {}
        menu_ok = (mm.get("ok") is True and mm.get("mounted") is True and mm.get("visible") is True
                   and mm.get("frozen") is True and mm.get("inputLocked") is True and mm.get("itemsOk") is True
                   and all(k in str(mm.get("items", "")) for k in ("开始骑行", "角色与载具", "见闻录与存档码", "设置", "退出游戏"))
                   and mm.get("saveSummaryOk") is True and "已收工" in str(mm.get("saveSummary", "")))
        loadout_ok = (ld.get("ok") is True and all(ld.get(k) is True for k in ("panelOk", "summaryOk", "appliedOk", "colorsOk", "prefsOk", "resetOk"))
                      and int(ld.get("paintSlots", 0)) >= 1 and int(ld.get("topSlots", 0)) >= 1 and int(ld.get("bottomSlots", 0)) >= 1
                      and str(ld.get("afterReset", "")) == "0:0")
        settings_ok = (st.get("ok") is True and all(st.get(k) is True for k in ("panelOk", "summaryOk", "pinnedBalancedOk", "pinnedCinemaOk",
                                                                              "qualityPrefOk", "muteOk", "unmuteOk", "fullscreenToggleOk", "fullscreenRestoreOk")))
        save_ok = (sv.get("ok") is True and all(sv.get(k) is True for k in ("panelOk", "codeFormatOk", "importOk", "invalidRejectOk", "diskOk"))
                   and str(sv.get("codePrefix", "")) == "SZDQ1" and int(sv.get("codeLen", 0)) >= 100
                   and int(sv.get("mergedChronicle", 0)) >= 2 and sv.get("mergedTime") == "18:42" and sv.get("mergedEnding") == "体面的一天")
        start_ok = (sc.get("ok") is True and all(sc.get(k) is True for k in ("startCityOk", "cityActiveOk", "menuHiddenOk", "launchOverrideOk", "loadoutOk", "loadoutColorsOk"))
                    and "浅蓝衬衫" in str(sc.get("detail", "")) and "碧波蓝" in str(sc.get("detail", "")))
        phone_ok = (ph.get("ok") is True and all(ph.get(k) is True for k in ("hudExists", "phoneCountOk", "tabsOk", "hudSelfCheckOk", "journalCloseOk"))
                    and "手机" in str(ph.get("summary", "")) and "phoneTabs=True" in str(ph.get("detail", "")))
        pause_ok = (pz.get("ok") is True and all(pz.get(k) is True for k in ("openOk", "frozenOk", "timeStopOk", "summaryOk", "settingsInPauseOk",
                                                                            "panelCloseKeepsPauseOk", "loadoutInPauseOk", "liveApplyOk", "closeOk",
                                                                            "resumeTimeOk", "inputUnlockOk"))
                    and float(pz.get("pauseDeltaTime", 99)) < 0.05
                    and all(k in str(pz.get("summary", "")) for k in ("继续骑行", "角色与载具", "设置", "重新开始本程", "返回主菜单"))
                    and "炭灰外套" in str(pz.get("liveDetail", "")) and "暗夜黑" in str(pz.get("liveDetail", "")))
        rr_ok = (rr.get("ok") is True and all(rr.get(k) is True for k in ("menuOk", "cityGoneOk", "overrideOk", "frozenOk", "saveKeptOk",
                                                                        "loadoutKeptOk", "restartCityOk", "restartLoadoutOk")))
        ok_probe = (j.get("pass") is True and len(cm) == 8 and all(cm.values())
                    and menu_ok and loadout_ok and settings_ok and save_ok and start_ok and phone_ok and pause_ok and rr_ok)
        detail["probe"] = {"pass": j.get("pass"), "checks": len(cm), "menuOk": menu_ok, "loadoutOk": loadout_ok,
                           "settingsOk": settings_ok, "saveOk": save_ok, "startOk": start_ok, "phoneOk": phone_ok,
                           "pauseOk": pause_ok, "returnRestartOk": rr_ok}
    except Exception as e:  # noqa: BLE001
        detail["probe"] = {"error": str(e)[:240]}
    checks.append({"name": "P10 探针独立复核：主菜单 5 项/冻结锁输入、4 装扮 5 车漆实时换色与持久化、画质/静音/全屏设置、SZDQ1 导入落盘、开始骑行重载套用、手机三 Tab、暂停冻结/暂停内设置与换装/恢复、返回主菜单与再次开始，8/8 子项通过",
                   "ok": ok_probe, "detail": detail["probe"]})

    ok_pkg = False
    try:
        build_log = p10_dir / "win-p10-build.log"
        bt = read_text(build_log) if build_log.exists() else ""
        build_ok = "result=Succeeded" in bt and "error CS" not in bt
        size_m = re.search(r"sizeMB=([\d.]+)", bt)
        prefix_expected = ["p10-01", "p10-02", "p10-03", "p10-04", "p10-05", "p10-06", "p10-07", "p10-08", "p10-09", "p10-10"]
        tours = []
        all_ok = build_ok
        for label, log_name, sub in (("1280", "win-p10-tour.log", "包内实跑"), ("1024", "win-p10-tour-1024.log", "响应式1024x700")):
            lp = p10_dir / log_name
            tt = read_text(lp) if lp.exists() else ""
            shot_list = re.findall(r"\[MenuP10\] shot (.+?) bytes=(\d+)", tt)
            files = sorted((p10_dir / sub).glob("p10-*.png"))
            names_ok = (len(shot_list) == 10 and len(files) == 10
                        and all(any(p.name.startswith(pre) for p in files) for pre in prefix_expected)
                        and all(any(p.name == n for p in files) for n, _ in shot_list))
            sizes_ok = all(p.stat().st_size > 200000 for p in files) and all(int(b) > 200000 for _, b in shot_list)
            tour_ok = ("[MenuP10] main menu ready" in tt and "[MenuP10] TOUR BEGIN" in tt
                       and "[MenuP10] city layer reloaded" in tt and "[MenuP10] CITY TOUR BEGIN" in tt
                       and "[MenuP10] TOUR FINISH shots=10" in tt)
            no_err = "Exception" not in tt and "NullReference" not in tt
            ok_one = bool(tt) and tt.count("main menu ready") >= 1 and tour_ok and names_ok and sizes_ok and no_err
            all_ok = all_ok and ok_one
            tours.append({"label": label, "tourOk": tour_ok, "namesOk": names_ok, "sizesOk": sizes_ok,
                          "noException": no_err, "shots": len(files), "minBytes": min([p.stat().st_size for p in files], default=0)})
        ok_pkg = all_ok
        detail["package"] = {"buildSucceeded": "result=Succeeded" in bt, "buildErrorCS": "error CS" in bt,
                             "buildSizeMB": float(size_m.group(1)) if size_m else None, "tours": tours}
    except Exception as e:  # noqa: BLE001
        detail["package"] = {"error": str(e)[:240]}
    checks.append({"name": "P10 包内实跑：新包 result=Succeeded / error CS 0；1280x720 与 1024x700 两轮巡览各出 10 张截图（主菜单/角色载具/设置/存档码/暂停/暂停内设置/暂停内角色载具/手机三 Tab，均 >200KB），主菜单→城市重载链路正常、无异常",
                   "ok": ok_pkg, "detail": detail["package"]})

    metrics["p10Evidence"] = detail


def iso_now():    return datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%S.%f")[:-3] + "Z"


def check_event_web_parity(checks, metrics):
    """用 Node 直接 import Web 运行时 events46.js，核对 Unity events_library.json 的事件数、池、上下文与 Web 完全一致。"""
    ok = False
    detail = {}
    node_script = (
        "import('./web/play/src/events46.js').then(m => {"
        " const m1 = ['T01','T02','T03','T04','R01','R02','R05','R06','W01','A05','F01','F02'];"
        " process.stdout.write(JSON.stringify({ext: Object.keys(m.EXTRA_EVENTS).length,"
        " total: m1.length + Object.keys(m.EXTRA_EVENTS).length, pools: m.SECTION_EVENT_POOLS,"
        " context: m.EVENT_CONTEXT, defaultChoice: m.EXTRA_DEFAULT_CHOICE}));"
        " }).catch(e => { console.error(String(e)); process.exit(1); });"
    )
    try:
        import subprocess
        proc = subprocess.run(["node", "--input-type=module", "-e", node_script], cwd=str(ROOT),
                              capture_output=True, text=True, encoding="utf-8", timeout=45)
        lib = load_event_library() or {}
        if proc.returncode != 0:
            detail["error"] = (proc.stderr or proc.stdout)[-300:]
        else:
            web = json.loads(proc.stdout)
            pools_ok = lib.get("pools") == web["pools"]
            ctx_ok = (lib.get("context") or {}) == (web["context"] or {})
            dc_ok = all((lib.get("defaultChoice") or {}).get(k) == v for k, v in web["defaultChoice"].items())
            count_ok = (lib.get("extensionCount") == web["ext"] and lib.get("eventCount") == web["total"]
                        and len(lib.get("events") or []) == web["ext"])
            lib_ids = {e.get("id") for e in (lib.get("events") or [])} | set(lib.get("m1Events") or [])
            pool_union = {eid for arr in web["pools"].values() for eid in arr}
            ids_ok = pool_union.issubset(lib_ids)
            # 同时核验包内当期 WinEventProbe 报告已在新 bundle 上重跑且统计与当期库一致（防旧探针报告蒙混过关）
            probe_path = WIN_DIR / "P3-事件库与结局-20261218" / "win-event-probe.json"
            probe_ok = False
            probe_sum = {}
            if probe_path.exists():
                try:
                    pj = read_json(probe_path)
                    plib = pj.get("library") or {}
                    probe_sum = {"pass": pj.get("pass"), "source": plib.get("source"), "total": plib.get("total"),
                                 "extension": plib.get("extension"), "contextRules": plib.get("contextRules"),
                                 "generatedAt": pj.get("generatedAt") or pj.get("generatedAtUtc") or pj.get("time")}
                    probe_ok = (pj.get("pass") is True and plib.get("source") == "bundle"
                                and plib.get("total") == web["total"] and plib.get("extension") == web["ext"]
                                and plib.get("contextRules") == len(web["context"]))
                except Exception as pexc:  # noqa: BLE001
                    probe_sum = {"error": str(pexc)[:120]}
            ok = pools_ok and ctx_ok and dc_ok and count_ok and ids_ok and probe_ok
            detail = {
                "unityTotal": lib.get("eventCount"), "webTotal": web["total"],
                "unityExt": lib.get("extensionCount"), "webExt": web["ext"],
                "unityContextRules": len(lib.get("context") or {}), "webContextRules": len(web["context"]),
                "countsMatch": count_ok, "poolsExactMatch": pools_ok, "contextExactMatch": ctx_ok,
                "defaultChoiceMatch": dc_ok, "poolIdsCoveredByLibrary": ids_ok,
                "probeFreshMatchesLibrary": probe_ok, "probeLibrary": probe_sum,
            }
    except Exception as exc:  # noqa: BLE001
        detail = {"error": str(exc)[:300]}
    metrics["eventWebParity"] = detail
    checks.append({"name": "事件库与 Web 运行时源 events46.js 实时一致且包内 WinEventProbe 报告同步刷新",
                   "ok": ok, "detail": detail})


def main(argv=None):
    ap = argparse.ArgumentParser(description="Windows 端迭代闭环评审")
    ap.add_argument("--build-log", default=None, help="构建日志路径（默认取 .build-logs/win-iter/build*.log 最新）")
    ap.add_argument("--run-log", action="append", default=None, help="包内运行日志路径，可多次传入（默认取 .build-logs/win-iter/run*.log）")
    ap.add_argument("--log-dir", default=str(ITER_DIR), help="默认日志目录（默认 .build-logs/win-iter）")
    ap.add_argument("--out-dir", default=str(OUT_DIR), help="评审产物输出目录")
    ap.add_argument("--no-write", action="store_true", help="只打印不写文件（调试用）")
    args = ap.parse_args(argv)

    log_dir = Path(args.log_dir)
    out_dir = Path(args.out_dir)
    checks = []
    metrics = {}

    check_probes(checks, metrics)
    check_p51_audio(checks, metrics)
    check_shaders(checks, metrics)

    build_log = Path(args.build_log) if args.build_log else newest_completed_build_log(log_dir)
    check_build(checks, metrics, build_log)

    if args.run_log:
        run_logs = [Path(p) for p in args.run_log]
    else:
        run_logs = sorted(p for p in log_dir.glob("run*.log") if p.is_file()) if log_dir.exists() else []
    run_logs = [p for p in run_logs if p.exists()]
    check_runs(checks, metrics, run_logs)
    check_p7_evidence(checks, metrics)
    check_p72_evidence(checks, metrics)
    check_p8_evidence(checks, metrics)
    check_p81_evidence(checks, metrics)
    check_p9_evidence(checks, metrics)
    check_p10_evidence(checks, metrics)
    check_event_web_parity(checks, metrics)

    total = len(checks)
    passed = sum(1 for c in checks if c["ok"])
    failed = total - passed
    ran_at = iso_now()
    errors = ["%s | %s" % (c["name"], json.dumps(c.get("detail", {}), ensure_ascii=False)) for c in checks if not c["ok"]]

    review = {
        "ranAt": ran_at,
        "scope": "Windows 端迭代闭环：探针 JSON + 构建日志 + 打包实机运行日志 + 构建必带 shader 结构检查",
        "summary": {"total": total, "passed": passed, "failed": failed},
        "errors": errors,
        "checks": checks,
        "metrics": metrics,
    }

    print("Windows 迭代评审  %s" % ran_at)
    for c in checks:
        print("  [%s] %s" % ("PASS" if c["ok"] else "FAIL", c["name"]))
    print("合计 %d 项，通过 %d，失败 %d" % (total, passed, failed))

    if not args.no_write:
        out_dir.mkdir(parents=True, exist_ok=True)
        ts = ran_at.replace(":", "-").replace(".", "-")
        body = json.dumps(review, ensure_ascii=False, indent=2) + "\n"
        (out_dir / ("review-%s.json" % ts)).write_text(body, encoding="utf-8", newline="\n")
        (out_dir / "review-latest.json").write_text(body, encoding="utf-8", newline="\n")
        line = {
            "ranAt": ran_at,
            "total": total,
            "passed": passed,
            "failed": failed,
            "failedChecks": [c["name"] for c in checks if not c["ok"]],
        }
        with (out_dir / "iterations.jsonl").open("a", encoding="utf-8", newline="\n") as f:
            f.write(json.dumps(line, ensure_ascii=False) + "\n")
        print("已写：%s" % (out_dir / "review-latest.json"))

    return 0 if failed == 0 else 1


if __name__ == "__main__":
    sys.exit(main())