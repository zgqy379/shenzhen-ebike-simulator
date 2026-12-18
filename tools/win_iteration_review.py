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
    - 5 份探针 JSON：W1 时段光照 / W2 湿路反射 / W3 城区亮度与日景 / P1 气候系统 / P2 五段章节与规则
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
    8. P3 事件库：WinEventProbe 探针 pass=true（58 条事件、事件池、上下文、7 结局自检）；
       带 -p3-event-rotation 的包内运行日志（含 [EventLib] 行）必须：
       [EventLib] loaded(source=bundle,events=58,...) 且 picks ≥ 4、覆盖 ≥3 个段、无相邻重复，
       每次 pick 的 id 必须在该段事件池里，path=context 的 pick 必须满足 events_library.json 的 EVENT_CONTEXT。
       —— 门禁用源数据 events_library.json 独立复核，而不是只信探针结论。
"""
import argparse
import datetime
import json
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
]

REQUIRED_SHADERS = ["LightPool", "WetRoadOverlay"]
CLIMATE_NAME_HINTS = ("climate", "storm", "rain", "thunder", "typhoon", "humid", "clear", "cloudy")
REQUIRED_SECTIONS = ("S1", "S2", "S3", "S4", "S5")
POOLS_MIN = 18
EVENT_LIB_PATH = ROOT / "game" / "Assets" / "Config" / "Rules" / "events_library.json"
EVENTLIB_PICK_RE = re.compile(
    r"\[EventLib\] pick #(\d+) id=([A-Z]\d+) name=.*? section=(S\d) pool=(\S+) path=([a-z]+) "
    r"ctx=(\S+) ctxSource=(\S+) scanned=(\d+) t=([\d.]+)s next=([\d.]+)s")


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
            ev = {"loaded": "[EventLib] loaded(" in text and "events=58" in text and "source=bundle" in text,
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
                    if p["id"] not in pool:
                        problems.append("#%d %s 不在 %s 事件池" % (p["n"], p["id"], p["section"]))
                    if p["id"] not in all_ids:
                        problems.append("#%d %s 不在 58 条事件库" % (p["n"], p["id"]))
                    if p["path"] not in ("context", "relaxed", "plain", "cycle"):
                        problems.append("#%d 未知 path=%s" % (p["n"], p["path"]))
                    if p["path"] == "context":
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
            checks.append({"name": "包内运行 %s：事件库从 bundle 加载 58 条（[EventLib] loaded(... events=58 ...)）" % name,
                           "ok": ok_loaded, "detail": {"loaded": ev["loaded"]}})
            checks.append({"name": "包内运行 %s：事件轮换 picks≥4、覆盖≥3 段、池/上下文/去重独立复核通过" % name,
                           "ok": ok_picks,
                           "detail": {"picks": len(picks), "sections": sections_hit, "problems": problems[:6]}})
        runs[name] = info
    metrics["runs"] = runs
    p3_logs = [n for n, i in runs.items() if "eventLibrary" in i]
    checks.append({"name": "至少一份包内运行日志带 -p3-event-rotation 的证据（含 [EventLib] 行）", "ok": bool(p3_logs),
                   "detail": {"logs": p3_logs}})


def iso_now():
    return datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%S.%f")[:-3] + "Z"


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
    check_shaders(checks, metrics)

    build_log = Path(args.build_log) if args.build_log else newest_log(["build*.log"], log_dir)
    check_build(checks, metrics, build_log)

    if args.run_log:
        run_logs = [Path(p) for p in args.run_log]
    else:
        run_logs = sorted(p for p in log_dir.glob("run*.log") if p.is_file()) if log_dir.exists() else []
    run_logs = [p for p in run_logs if p.exists()]
    check_runs(checks, metrics, run_logs)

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