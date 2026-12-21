#!/usr/bin/env python3
"""Windows 端 P7.2 性能预算收口证据采集脚本（2026-12-21，可复跑）。

与 P7 的 tools/win_p7b_evidence.py 同流程，但：包在 .build-logs/win-p72/build，日志在 .build-logs/win-p72，
输出到 验收/Windows/P7.2-性能预算收口-20261221/（不覆盖 P7 历史证据）。

用法：
  python tools/win_p7b_evidence.py --coldstart --runs 5
  python tools/win_p7b_evidence.py --soak-tier cinema --seconds 600
  python tools/win_p7b_evidence.py --soak-all --seconds 600

前置：已构建 Windows 包到 .build-logs/win-iter/build/ShenzhenEbikeSim.exe。
输出：验收/Windows/P7-画质与性能-20261218/
  coldstart.json             每档冷启动 5 轮（进程启动→[Quality] first-frame 行落盘墙钟与引擎内 realtime）
  soak-<tier>.json           每档 10 min 连续运行：每 20 s 采样 WorkingSet/Private，解析 [M1-PERF]/[Quality] 日志
  tier-<tier>-01-开局-HUD.png / tier-<tier>-02-结算.png（若自动跑测落盘）
日志：.build-logs/win-iter/p7/run-p7-<tier>.log、cold-<tier>-<n>.log
"""
import argparse
import ctypes
import ctypes.wintypes as wt
import json
import os
import re
import shutil
import statistics
import subprocess
import sys
import time
from datetime import datetime, timezone, timedelta
from pathlib import Path

ROOT = Path(r"E:\深圳电鸡模拟器")
BUILD = ROOT / ".build-logs" / "win-p72" / "build"
EXE = BUILD / "ShenzhenEbikeSim.exe"
LOGDIR = ROOT / ".build-logs" / "win-p72"
OUT = ROOT / "验收" / "Windows" / "P7.2-性能预算收口-20261221"
TIERS = ["cinema", "balanced", "smooth"]
TARGET_FPS = {"cinema": 60, "balanced": 45, "smooth": 30}
COLD_LIMIT = {"cinema": 5.0, "balanced": 8.0, "smooth": 12.0}
TZ = timezone(timedelta(hours=8))


class PROCESS_MEMORY_COUNTERS(ctypes.Structure):
    _fields_ = [
        ("cb", wt.DWORD),
        ("PageFaultCount", wt.DWORD),
        ("PeakWorkingSetSize", ctypes.c_size_t),
        ("WorkingSetSize", ctypes.c_size_t),
        ("QuotaPeakPagedPoolUsage", ctypes.c_size_t),
        ("QuotaPagedPoolUsage", ctypes.c_size_t),
        ("QuotaPeakNonPagedPoolUsage", ctypes.c_size_t),
        ("QuotaNonPagedPoolUsage", ctypes.c_size_t),
        ("PagefileUsage", ctypes.c_size_t),
        ("PeakPagefileUsage", ctypes.c_size_t),
    ]


def now_iso():
    return datetime.now(TZ).isoformat(timespec="seconds")


def read_mem_mb(pid):
    """返回 (workingSetMB, privateMB)；进程退出返回 None。"""
    PROCESS_QUERY_LIMITED_INFORMATION = 0x1000
    PROCESS_VM_READ = 0x0010
    h = ctypes.windll.kernel32.OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION | PROCESS_VM_READ, False, int(pid))
    if not h:
        return None
    try:
        c = PROCESS_MEMORY_COUNTERS()
        c.cb = ctypes.sizeof(PROCESS_MEMORY_COUNTERS)
        ok = ctypes.windll.psapi.GetProcessMemoryInfo(h, ctypes.byref(c), c.cb)
        if not ok:
            return None
        ws = c.WorkingSetSize / (1024.0 * 1024.0)
        pf = c.PagefileUsage / (1024.0 * 1024.0)
        peak = c.PeakWorkingSetSize / (1024.0 * 1024.0)
        return round(ws, 1), round(pf, 1), round(peak, 1)
    finally:
        ctypes.windll.kernel32.CloseHandle(h)


def clear_logs():
    d = BUILD / "Logs"
    if d.exists():
        for p in d.glob("*"):
            try:
                if p.is_file():
                    p.unlink()
            except OSError:
                pass


def kill_proc(proc, timeout=5):
    if proc.poll() is None:
        try:
            proc.terminate()
        except Exception:
            pass
        try:
            proc.wait(timeout=timeout)
        except Exception:
            try:
                proc.kill()
            except Exception:
                pass


def base_args(tier, logpath, extra):
    return [
        str(EXE), "-screen-fullscreen", "0", "-screen-width", "1280", "-screen-height", "720",
        "-quality=" + tier, "-logFile", str(logpath),
    ] + extra


def read_text(path):
    try:
        return Path(path).read_text(encoding="utf-8", errors="ignore")
    except OSError:
        return ""


def parse_perf(text):
    # [M1-PERF] fps=61.2 drawCalls=... triangles=...
    samples = []
    for ln in text.splitlines():
        if "[M1-PERF]" not in ln:
            continue
        m = re.search(r"fps=([0-9.]+)", ln)
        dc = re.search(r"drawCalls=(\d+)", ln)
        tri = re.search(r"triangles=(\d+)", ln)
        if m:
            samples.append({
                "fps": float(m.group(1)),
                "drawCalls": int(dc.group(1)) if dc else None,
                "triangles": int(tri.group(1)) if tri else None,
                "raw": ln.strip(),
            })
    return samples


def summarize_perf(samples):
    if not samples:
        return {"samples": 0}
    def col(key):
        return [s[key] for s in samples if s.get(key) is not None]
    fps = col("fps")
    dc = col("drawCalls")
    tri = col("triangles")
    # 丢弃前 2 个样本（启动/着色器编译抖动），剩余为稳态样本
    steady = samples[2:] if len(samples) > 4 else samples
    def sc(key):
        return [s[key] for s in steady if s.get(key) is not None]
    sfps, sdc, stri = sc("fps"), sc("drawCalls"), sc("triangles")
    out = {
        "samples": len(samples),
        "steadySamples": len(steady),
        "fpsAvg": round(statistics.mean(fps), 2),
        "fpsMedian": round(statistics.median(fps), 2),
        "fpsMin": round(min(fps), 2),
        "fpsMax": round(max(fps), 2),
        "steadyFpsMedian": round(statistics.median(sfps), 2) if sfps else None,
        "steadyFpsMin": round(min(sfps), 2) if sfps else None,
    }
    if dc:
        out.update({
            "drawCallsMedian": int(statistics.median(dc)),
            "drawCallsMax": max(dc),
            "steadyDrawCallsMedian": int(statistics.median(sdc)) if sdc else None,
            "steadyDrawCallsMax": max(sdc) if sdc else None,
        })
    if tri:
        out.update({
            "trianglesMedian": int(statistics.median(tri)),
            "trianglesMax": max(tri),
            "steadyTrianglesMedian": int(statistics.median(stri)) if stri else None,
            "steadyTrianglesMax": max(stri) if stri else None,
        })
    return out


def quality_lines(text):
    return [ln.strip() for ln in text.splitlines() if "[Quality]" in ln]


def error_lines(text):
    bad = []
    pats = ("Exception", "NullReference", "Crash", "Error: ", "[Error]")
    for ln in text.splitlines():
        if any(p in ln for p in pats):
            # 已知/无害行排除：Unity 启动常见 license telemetry 等
            if "Telemetry" in ln or "diagnostics" in ln.lower():
                continue
            bad.append(ln.strip()[:240])
    return bad[:40]


def run_soak(tier, seconds):
    LOGDIR.mkdir(parents=True, exist_ok=True)
    OUT.mkdir(parents=True, exist_ok=True)
    logpath = LOGDIR / f"run-p72-{tier}.log"
    if logpath.exists():
        logpath.unlink()
    clear_logs()
    args = base_args(tier, logpath, [
        "-climate=summer,day,storm", "-m0-event-autochoice", "-m0-event-autodrive", "-m0-event-autorestart-loop",
    ])
    started_at = now_iso()
    t0 = time.monotonic()
    proc = subprocess.Popen(args, cwd=str(BUILD))
    samples = []
    next_sample = 0.0
    exit_reason = "completed"
    while True:
        elapsed = time.monotonic() - t0
        if elapsed >= next_sample:
            mem = read_mem_mb(proc.pid)
            if mem:
                samples.append({
                    "t": round(elapsed, 1),
                    "workingSetMB": mem[0],
                    "privateMB": mem[1],
                    "peakWorkingSetMB": mem[2],
                })
            next_sample += 20.0
        if elapsed >= seconds:
            exit_reason = "killed-after-soak"
            kill_proc(proc)
            break
        if proc.poll() is not None:
            exit_reason = f"process-exited-early-code-{proc.returncode}"
            break
        time.sleep(1.0)
    ended_at = now_iso()
    time.sleep(0.5)
    text = read_text(logpath)
    perf = parse_perf(text)
    perf_summary = summarize_perf(perf)
    rounds_completed = len(re.findall(r"\[M0Loop\] 本轮结算 轮=", text))
    errs = error_lines(text)
    qlines = quality_lines(text)
    downgrades = [ln for ln in qlines if "auto-downgrade" in ln]
    # 内存：丢弃前 20s 的启动分配，比较 20s 后首个样本与末个样本
    stable = [s for s in samples if s["t"] >= 20.0]
    ws_start = stable[0]["workingSetMB"] if stable else (samples[0]["workingSetMB"] if samples else 0)
    ws_end = samples[-1]["workingSetMB"] if samples else 0
    priv_start = stable[0]["privateMB"] if stable else (samples[0]["privateMB"] if samples else 0)
    priv_end = samples[-1]["privateMB"] if samples else 0
    peak_ws = max([s["workingSetMB"] for s in samples], default=0)
    peak_private = max([s["privateMB"] for s in samples], default=0)
    duration_actual = round(time.monotonic() - t0, 1)

    # 找该档的 [Quality] apply 行与运行模式
    apply_lines = [ln for ln in qlines if " apply tier=" in ln]
    pinned_ok = any(f"tier={tier}" in ln and "mode=pinned" in ln for ln in apply_lines) if apply_lines else False

    shots = []
    for src_name, dst_name in [
        ("m0-auto-01-idle.png", f"tier-{tier}-01-开局-HUD.png"),
        ("m0-auto-04-summary.png", f"tier-{tier}-02-结算.png"),
    ]:
        src = BUILD / "Logs" / src_name
        if src.exists() and src.stat().st_size > 10000:
            dst = OUT / dst_name
            shutil.copyfile(src, dst)
            shots.append({"file": dst_name, "bytes": dst.stat().st_size})

    min_rounds = max(1, int(seconds / 90))
    ok = (duration_actual >= seconds - 2.0 and exit_reason == "killed-after-soak"
          and len(samples) >= max(5, int(seconds / 20) - 2)
          and len(errs) == 0 and len(downgrades) == 0 and pinned_ok
          and rounds_completed >= min_rounds
          and perf_summary.get("samples", 0) >= max(3, int(seconds / 60) - 1))
    result = {
        "generatedBy": "tools/win_p7b_evidence.py",
        "tier": tier,
        "targetFps": TARGET_FPS[tier],
        "plannedSeconds": seconds,
        "durationSeconds": duration_actual,
        "startedAt": started_at,
        "endedAt": ended_at,
        "exitReason": exit_reason,
        "command": " ".join(args),
        "logPath": str(logpath.relative_to(ROOT)),
        "qualityApplyPinned": pinned_ok,
        "qualityLines": qlines[:12],
        "autoDowngradeCount": len(downgrades),
        "m1Perf": perf_summary,
        "roundsCompleted": rounds_completed,
        "memory": {
            "samples": samples,
            "stableStartWorkingSetMB": ws_start,
            "endWorkingSetMB": ws_end,
            "growthWorkingSetMB": round(ws_end - ws_start, 1),
            "stableStartPrivateMB": priv_start,
            "endPrivateMB": priv_end,
            "growthPrivateMB": round(priv_end - priv_start, 1),
            "peakWorkingSetMB": peak_ws,
            "peakPrivateMB": peak_private,
        },
        "errorLines": errs,
        "shots": shots,
        "ok": bool(ok),
    }
    outpath = OUT / f"soak-{tier}.json"
    outpath.write_text(json.dumps(result, ensure_ascii=False, indent=2) + "\n", encoding="utf-8", newline="\n")
    print(f"[soak] {tier} done duration={duration_actual}s ok={ok} perf={perf_summary} memGrowthWS={result['memory']['growthWorkingSetMB']}MB errors={len(errs)} shots={len(shots)}", flush=True)
    return result


def run_coldstart(tier, runs):
    LOGDIR.mkdir(parents=True, exist_ok=True)
    OUT.mkdir(parents=True, exist_ok=True)
    results = []
    for i in range(1, runs + 1):
        logpath = LOGDIR / f"cold-{tier}-{i}.log"
        if logpath.exists():
            logpath.unlink()
        args = base_args(tier, logpath, [])
        t0 = time.monotonic()
        proc = subprocess.Popen(args, cwd=str(BUILD))
        wall = None
        engine_rt = None
        deadline = t0 + 40.0
        while time.monotonic() < deadline:
            text = read_text(logpath)
            m = re.search(r"\[Quality\] first-frame realtime=([0-9.]+)s", text)
            if m:
                wall = round(time.monotonic() - t0, 3)
                engine_rt = float(m.group(1))
                break
            if proc.poll() is not None:
                break
            time.sleep(0.02)
        alive = proc.poll() is None
        kill_proc(proc)
        time.sleep(0.4)
        text = read_text(logpath)
        qlines = [ln.strip() for ln in text.splitlines() if "[Quality] first-frame" in ln or "[Quality] apply tier=" in ln]
        ok = wall is not None and wall <= COLD_LIMIT[tier] * 1.5  # 单轮记录，达标看 5 轮中位数
        results.append({
            "run": i,
            "wallSeconds": wall,
            "engineRealtimeSeconds": engine_rt,
            "processAliveAtMarker": alive,
            "ok": ok,
            "qualityLines": qlines[:4],
            "logPath": str(logpath.relative_to(ROOT)),
        })
        print(f"[coldstart] {tier} #{i} wall={wall}s engine={engine_rt}s alive={alive}", flush=True)
    walls = [r["wallSeconds"] for r in results if r["wallSeconds"] is not None]
    med = round(statistics.median(walls), 3) if walls else None
    p90 = round(sorted(walls)[int(len(walls) * 0.9) - 1], 3) if walls else None
    evidence_ok = len(walls) == runs and med is not None
    within_limit = med is not None and med <= COLD_LIMIT[tier]
    return {
        "tier": tier,
        "runs": runs,
        "limitSeconds": COLD_LIMIT[tier],
        "wallSeconds": walls,
        "medianSeconds": med,
        "maxSeconds": max(walls) if walls else None,
        "engineRealtimeSeconds": [r["engineRealtimeSeconds"] for r in results if r["engineRealtimeSeconds"] is not None],
        "withinLimit": bool(within_limit),
        "results": results,
        "ok": bool(evidence_ok),
        "generatedAt": now_iso(),
    }


def run_coldstart_all(runs):
    out = {"generatedBy": "tools/win_p7b_evidence.py", "runsPerTier": runs, "tiers": {}, "generatedAt": now_iso()}
    all_ok = True
    for t in TIERS:
        r = run_coldstart(t, runs)
        out["tiers"][t] = r
        all_ok = all_ok and r["ok"]
    out["ok"] = all_ok
    (OUT / "coldstart.json").write_text(json.dumps(out, ensure_ascii=False, indent=2) + "\n", encoding="utf-8", newline="\n")
    print(f"[coldstart] all ok={all_ok}", flush=True)
    return out


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--soak-tier", choices=TIERS)
    ap.add_argument("--soak-all", action="store_true")
    ap.add_argument("--seconds", type=float, default=600.0)
    ap.add_argument("--coldstart", action="store_true")
    ap.add_argument("--runs", type=int, default=5)
    ap.add_argument("--tiers", nargs="*", choices=TIERS, help="仅 --soak-all 时限定档位")
    a = ap.parse_args()
    if not EXE.exists():
        print("ERROR: missing exe " + str(EXE), file=sys.stderr)
        sys.exit(2)
    if a.coldstart:
        run_coldstart_all(a.runs)
    if a.soak_tier:
        run_soak(a.soak_tier, a.seconds)
    if a.soak_all:
        for t in (a.tiers or TIERS):
            run_soak(t, a.seconds)


if __name__ == "__main__":
    main()