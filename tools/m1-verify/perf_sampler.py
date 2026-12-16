#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""M1 Android 性能采样器（adb + Python 标准库，无第三方依赖）。

采集内容：帧率（平均 / 1% low / 最低帧）、draw call、三角形数、内存随时间曲线
（默认每 5 分钟一个采样）、崩溃 / ANR / 卡死 / 穿模事件、系统温度与电量、首屏时间。

产物：
  <outdir>/m1-perf-data.json      机器可读汇总（验收证据汇总器读它）
  <outdir>/m1-perf-report.md      Markdown 性能报告（字段对齐 M1 验收项）
  <outdir>/raw/*                  原始 adb 输出（gfxinfo / meminfo / logcat / battery ...）

原则：模拟器数据一律标注「非真机基线」，不判定为通过（需求文档 12.10：没有证据的完成不算完成）。
"""

import argparse
import json
import os
import re
import shutil
import subprocess
import sys
import time
from datetime import datetime

try:  # Windows 控制台默认 GBK，强制 UTF-8 输出
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    sys.stderr.reconfigure(encoding="utf-8", errors="replace")
except Exception:
    pass

ADB_DEFAULT = r"D:\Androidsdk\platform-tools\adb.exe"
PKG_DEFAULT = "com.szdq.shenzhenebike"
ACTIVITY_DEFAULT = "com.unity3d.player.UnityPlayerActivity"

# M1 性能预算（验收标准.md 4.1 / M1 方案表 A、B）
TIER_BUDGET = {
    "high": {"fps": 60, "coldstart": 5.0, "drawcall": 600, "tris": 2_500_000, "mem_mb": 2560},
    "mid":  {"fps": 45, "coldstart": 8.0, "drawcall": 300, "tris": 800_000,   "mem_mb": 1229},
    "low":  {"fps": 30, "coldstart": 12.0, "drawcall": 150, "tris": 300_000,  "mem_mb": 700},
}
TIER_NAME = {"high": "高档", "mid": "中档", "low": "低档"}


# ---------------------------------------------------------------- adb 封装
class Adb:
    def __init__(self, adb_path, serial=None, timeout=60):
        self.path = adb_path
        self.serial = serial
        self.timeout = timeout

    def run(self, args, timeout=None, binary=False):
        cmd = [self.path]
        if self.serial:
            cmd += ["-s", self.serial]
        cmd += list(args)
        try:
            p = subprocess.run(cmd, capture_output=True, timeout=timeout or self.timeout)
        except subprocess.TimeoutExpired:
            return 124, b"" if binary else "", "timeout"
        out = p.stdout
        if not binary:
            out = out.decode("utf-8", "replace")
            err = p.stderr.decode("utf-8", "replace")
        else:
            err = ""
        return p.returncode, out, err

    def shell(self, cmd, timeout=30):
        rc, out, err = self.run(["shell", *cmd], timeout=timeout)
        return out if rc == 0 else ""

    def getprop(self, name):
        return self.shell(["getprop", name]).strip()

    def save(self, args, path, timeout=60):
        rc, out, err = self.run(args, timeout=timeout)
        with open(path, "w", encoding="utf-8", errors="replace") as f:
            f.write(out if isinstance(out, str) else str(out))
        return rc


# ---------------------------------------------------------------- 解析
def parse_am_start_w(text):
    res = {}
    for key, name in (("ThisTime", "this_time_ms"), ("TotalTime", "total_time_ms"), ("WaitTime", "wait_time_ms")):
        m = re.search(key + r":\s*(\d+)", text)
        if m:
            res[name] = int(m.group(1))
    return res


def parse_sf_latency(text):
    """SurfaceFlinger --latency：首行刷新周期(ns)，之后每行 present 时间(ns)。返回 present 时间列表。"""
    times = []
    lines = [l.strip() for l in text.splitlines() if l.strip()]
    for l in lines[1:]:
        parts = l.split()
        if len(parts) >= 2:
            try:
                vals = [int(x) for x in parts]
            except ValueError:
                continue
            t = vals[1] if vals[1] else vals[0]
            if t > 0:
                times.append(t)
    return times


def find_layer(sf_text, pkg):
    """从 SurfaceFlinger 输出里找应用图层名（形如 `VRI-<pkg>/<activity>#123` 或 `SurfaceView[...]#0`）。"""
    cands = []
    for m in re.finditer(r"[\w.\-]+(?:/[\w.$\-]+)*#\d+", sf_text):
        tok = m.group(0)
        if pkg in tok:
            cands.append(tok)
    for m in re.finditer(r"SurfaceView\[[^\]]+\]\(\w+[^)]*\)", sf_text):
        if pkg in m.group(0):
            cands.append(m.group(0))
    if not cands:
        return None
    # 优先 Activity 的 VRI 图层（应用内容所在），其次任意
    for pref in ("VRI-", "SurfaceView["):
        for c in cands:
            if c.startswith(pref):
                return c
    return cands[0]


def parse_gfxinfo_framestats(text):
    """返回每帧耗时（毫秒）。"""
    lines = text.splitlines()
    header = None
    rows = []
    for l in lines:
        if l.startswith("Flags,"):
            header = [h.strip() for h in l.strip().split(",")]
            continue
        if header and re.match(r"^\d+,\d+,", l.strip()):
            rows.append([p.strip() for p in l.strip().split(",")])
    if not header:
        return []
    idx = {}
    for i, h in enumerate(header):
        idx[h] = i
    durs = []
    for r in rows:
        if len(r) < len(header):
            continue
        try:
            start = int(r[idx["FrameStartTime"]]) if "FrameStartTime" in idx else None
            done = int(r[idx["FrameCompleted"]]) if "FrameCompleted" in idx else None
        except ValueError:
            continue
        if start and done and done >= start:
            durs.append((done - start) / 1e6)
    return durs


def parse_meminfo(text):
    out = {}
    m = re.search(r"TOTAL\s+PSS:\s*(\d+)", text)
    if m:
        out["pss_kb"] = int(m.group(1))
    m = re.search(r"TOTAL\s+RSS:\s*(\d+)", text)
    if m:
        out["rss_kb"] = int(m.group(1))
    m = re.search(r"TOTAL\s+SWAP\s+PSS:\s*(\d+)", text)
    if m:
        out["swap_kb"] = int(m.group(1))
    for key, pat in (("java_kb", r"Java Heap:\s*(\d+)"), ("native_kb", r"Native Heap:\s*(\d+)"),
                     ("code_kb", r"Code:\s*(\d+)"), ("graphics_kb", r"Graphics:\s*(\d+)"),
                     ("stack_kb", r"Stack:\s*(\d+)"), ("total_pss_kb", r"App Summary.*?Pss:\s*(\d+)")):
        m = re.search(pat, text)
        if m:
            out[key] = int(m.group(1))
    return out


def parse_battery(text):
    out = {}
    for key in ("level", "temperature", "voltage", "status", "health", "powered", "scale"):
        m = re.search(key + r":\s*(-?\d+)", text)
        if m:
            v = int(m.group(1))
            out[key] = v
    if "temperature" in out:
        out["temp_c"] = round(out["temperature"] / 10.0, 1)
    if "level" in out and "scale" in out and out["scale"]:
        out["level_pct"] = round(100.0 * out["level"] / out["scale"], 1)
    return out


def parse_thermal(text):
    """dumpsys thermalservice / sysfs 热区温度（摄氏度列表）。"""
    temps = []
    for m in re.finditer(r"temperature=([0-9.]+)", text):
        temps.append(round(float(m.group(1)), 1))
    for m in re.finditer(r"^Type:\s*(\S+)\n.*?Temperature:\s*([0-9.]+)", text, re.M | re.S):
        temps.append(round(float(m.group(2)), 1))
    return sorted(set(temps))


def pct(sorted_vals, p):
    """p 分位（线性插值）。"""
    if not sorted_vals:
        return None
    if len(sorted_vals) == 1:
        return sorted_vals[0]
    k = (len(sorted_vals) - 1) * (p / 100.0)
    f = int(k)
    c = min(f + 1, len(sorted_vals) - 1)
    return sorted_vals[f] + (sorted_vals[c] - sorted_vals[f]) * (k - f)


def frame_stats(deltas_ms):
    """输入相邻帧间隔（毫秒），返回 fps 统计。"""
    # 过滤亚毫秒间隔：那是同一帧的重复 present 时间戳，会把「平均 fps」拉飞
    d = sorted(x for x in deltas_ms if x >= 0.5)
    if not d:
        return {"frames": 0}
    med = pct(d, 50)
    avg_ms = sum(d) / len(d)
    jank = sum(1 for x in d if med and x > med * 1.5)
    return {
        "frames": len(d),
        "avg_fps": round(1000.0 / avg_ms, 2),
        "p1_low_fps": round(1000.0 / pct(d, 99), 2),
        "min_fps": round(1000.0 / max(d), 2),
        "max_fps": round(1000.0 / min(d), 2),
        "avg_frame_ms": round(avg_ms, 2),
        "p95_frame_ms": round(pct(d, 95), 2),
        "p99_frame_ms": round(pct(d, 99), 2),
        "median_frame_ms": round(med, 2),
        "jank_ratio": round(jank / len(d), 4),
    }


# ---------------------------------------------------------------- 引擎侧帧日志（本项目 M1PerfStats）
ENGINE_WINDOW_RE = re.compile(
    r"\[M1-PERF\]\s*fps=([\d.]+)\s+frameMs=([\d.]+).*?"
    r"drawCalls=(-?\d+)\s+triangles=(-?\d+).*?"
    r"p99Ms=([\d.]+)\s+low1Fps=([\d.]+)\s+maxMs=([\d.]+)")
ENGINE_AGG_RE = re.compile(
    r"\[M1-PERF60\]\s*seconds=([\d.]+)\s+frames=(\d+)\s+avgFps=([\d.]+).*?"
    r"p99Ms=([\d.]+)\s+low1Fps=([\d.]+)\s+maxMs=([\d.]+).*?"
    r"dcMax=(\d+)\s+triMax=(\d+)")


def parse_engine_perf(log_text):
    """解析 M1PerfStats 打印的 3s 窗口与 60s 聚合。

    采样器自带的 SurfaceFlinger/gfxinfo 路径在 BLAST SurfaceView 上可能取空，
    引擎日志是本项目的兜底且口径更接近真实脚本帧时间。返回汇总与逐窗序列。
    """
    windows, aggs = [], []
    if isinstance(log_text, str):
        log_text = log_text.splitlines()
    for line in log_text:
        m = ENGINE_WINDOW_RE.search(line)
        if m:
            windows.append({
                "fps": float(m.group(1)), "frame_ms": float(m.group(2)),
                "draw_calls": int(m.group(3)), "triangles": int(m.group(4)),
                "p99_ms": float(m.group(5)), "low1_fps": float(m.group(6)),
                "max_ms": float(m.group(7)),
            })
            continue
        m = ENGINE_AGG_RE.search(line)
        if m:
            aggs.append({
                "seconds": float(m.group(1)), "frames": int(m.group(2)),
                "avg_fps": float(m.group(3)), "p99_ms": float(m.group(4)),
                "low1_fps": float(m.group(5)), "max_ms": float(m.group(6)),
                "dc_max": int(m.group(7)), "tri_max": int(m.group(8)),
            })
    out = {"window_count": len(windows), "agg60_count": len(aggs)}
    if windows:
        fps = sorted(w["fps"] for w in windows)
        maxms = sorted(w["max_ms"] for w in windows)
        out.update({
            "fps_median": round(pct(fps, 50), 2),
            "fps_min": round(min(fps), 2),
            "fps_p1": round(pct(fps, 1), 2),
            "framems_median": round(pct(sorted(w["frame_ms"] for w in windows), 50), 2),
            "maxms_worst": round(maxms[-1], 2),
            "long_frames_over_100ms": sum(1 for w in windows if w["max_ms"] > 100),
            "draw_calls_max": max(w["draw_calls"] for w in windows),
            "triangles_max": max(w["triangles"] for w in windows),
        })
    if aggs:
        out["agg60_avgfps_min"] = round(min(a["avg_fps"] for a in aggs), 2)
        out["agg60_maxms_worst"] = round(max(a["max_ms"] for a in aggs), 2)
    out["windows"] = windows
    out["aggs60"] = aggs
    return out


# ---------------------------------------------------------------- 设备信息
def device_info(adb):
    info = {
        "serial": adb.serial,
        "model": adb.getprop("ro.product.model"),
        "manufacturer": adb.getprop("ro.product.manufacturer"),
        "android": adb.getprop("ro.build.version.release"),
        "sdk": adb.getprop("ro.build.version.sdk"),
        "abi": adb.getprop("ro.product.cpu.abi"),
        "ro_hardware": adb.getprop("ro.hardware"),
        "ro_build_fingerprint": adb.getprop("ro.build.fingerprint"),
    }
    qemu = adb.getprop("ro.kernel.qemu")
    chars = adb.getprop("ro.build.characteristics")
    emulator = qemu == "1" or "emulator" in (chars or "") or (info["ro_hardware"] or "") in ("ranchu", "goldfish", "vbox86")
    info["is_emulator"] = bool(emulator)
    if emulator:
        name = adb.shell(["emu", "avd", "name"]).strip()
        info["avd"] = name if name and name != "OK" else (info["serial"] or "(未命名 AVD)")
    return info


# ---------------------------------------------------------------- 采样主流程
class Sampler:
    def __init__(self, args, adb):
        self.a = args
        self.adb = adb
        self.raw = os.path.join(args.outdir, "raw")
        os.makedirs(self.raw, exist_ok=True)

    def log(self, msg):
        print("[%s] %s" % (datetime.now().strftime("%H:%M:%S"), msg), flush=True)

    # --- 启动
    def launch(self):
        a = self.a
        self.adb.shell(["logcat", "-c"], timeout=15)
        if a.intent_url:
            cmd = ["am", "start", "-W", "-a", a.intent_action or "android.intent.action.VIEW",
                   "-d", a.intent_url, "-n", f"{a.package}/{a.activity}"]
        else:
            cmd = ["am", "start", "-W", "-n", f"{a.package}/{a.activity}"]
        rc, out, err = self.adb.run(["shell"] + cmd, timeout=60)
        text = (out or "") + (err or "")
        with open(os.path.join(self.raw, "am-start.txt"), "w", encoding="utf-8") as f:
            f.write(text)
        info = parse_am_start_w(text)
        if "total_time_ms" not in info and not a.intent_url:
            rc2, out2, _ = self.adb.run(["shell", "monkey", "-p", a.package, "-c",
                                          "android.intent.category.LAUNCHER", "1"], timeout=60)
            info["monkey_fallback"] = rc2 == 0
        return info

    # --- 首帧
    def first_frame(self, timeout):
        """返回 {sources: {...}}。三种来源互为佐证，误差来源见报告。"""
        a = self.a
        res = {}
        t0 = time.time()
        layer = None
        while time.time() - t0 < timeout:
            sf = self.adb.shell(["dumpsys", "SurfaceFlinger"], timeout=20)
            layer = find_layer(sf, a.package)
            if layer:
                break
            time.sleep(0.3)
        if layer:
            res["layer"] = layer
            t1 = time.time()
            while time.time() - t1 < timeout:
                lat = self.adb.shell(["dumpsys", "SurfaceFlinger", "--latency", layer], timeout=20)
                times = parse_sf_latency(lat)
                if times:
                    res["sf_first_frame_s"] = round((max(times) - min(times)) / 1e9, 3)
                    res["sf_present_times"] = len(times)
                    break
                time.sleep(0.2)
        # logcat 标记
        if a.first_frame_marker:
            pat = re.compile(a.first_frame_marker, re.I)
            t2 = time.time()
            while time.time() - t2 < min(timeout, 20):
                lg = self.adb.shell(["logcat", "-d", "-v", "time"], timeout=30)
                for line in lg.splitlines():
                    if pat.search(line):
                        res["logcat_marker"] = line.strip()[:300]
                        break
                if "logcat_marker" in res:
                    break
                time.sleep(0.5)
        return res

    # --- 帧采样（单步；由 run_session 循环调用，便于同时采内存）
    def collect_frame_step(self, layer, state):
        """state = {seen:set, deltas:list, source:str}。返回 (source, 新增帧间隔毫秒列表)。"""
        new_deltas = []
        if layer:
            lat = self.adb.shell(["dumpsys", "SurfaceFlinger", "--latency", layer], timeout=20)
            times = parse_sf_latency(lat)
            new = sorted(t for t in times if t not in state["seen"])
            if new:
                state["source"] = state["source"] or "SurfaceFlinger --latency"
                state["seen"].update(new)
                allt = sorted(state["seen"])
                new_deltas = [(allt[i] - allt[i - 1]) / 1e6 for i in range(1, len(allt))
                              if allt[i] > allt[i - 1]]
                state["deltas"] += new_deltas
                return state["source"], new_deltas
        # 回退：gfxinfo framestats（SurfaceView 场景下 SurfaceFlinger 常拿不到）
        gi = self.adb.shell(["dumpsys", "gfxinfo", self.a.package, "framestats"], timeout=30)
        d = parse_gfxinfo_framestats(gi)
        if d:
            state["source"] = state["source"] or "dumpsys gfxinfo framestats"
            state["deltas"] += d
            return state["source"], d
        return state["source"], new_deltas

    def gfxinfo_summary(self):
        gi = self.adb.shell(["dumpsys", "gfxinfo", self.a.package], timeout=30)
        with open(os.path.join(self.raw, "gfxinfo-summary.txt"), "w", encoding="utf-8") as f:
            f.write(gi)
        out = {}
        m = re.search(r"Total frames rendered:\s*(\d+)", gi)
        if m:
            out["total_frames_rendered"] = int(m.group(1))
        m = re.search(r"Janky frames:\s*(\d+)", gi)
        if m:
            out["janky_frames"] = int(m.group(1))
        return out

    # --- 内存 / 电池 / 温度
    def sample_system(self, t_s):
        mem_raw = self.adb.shell(["dumpsys", "meminfo", self.a.package], timeout=30)
        mem = parse_meminfo(mem_raw)
        bat_raw = self.adb.shell(["dumpsys", "battery"], timeout=20)
        bat = parse_battery(bat_raw)
        th_raw = self.adb.shell(["dumpsys", "thermalservice"], timeout=20)
        if not th_raw.strip():
            th_raw = self.adb.shell(["cat", "/sys/class/thermal/thermal_zone0/type",
                                     "/sys/class/thermal/thermal_zone0/temp"], timeout=20)
        temps = parse_thermal(th_raw)
        pid = self.adb.shell(["pidof", self.a.package]).strip()
        return {
            "t_s": t_s,
            "pid": pid,
            "memory": mem,
            "battery": bat,
            "thermal_c": temps,
            "battery_raw": (bat_raw or "")[-1500:],
            "thermal_raw": (th_raw or "")[-1500:],
        }

    # --- 事件
    def collect_events(self):
        ev = {"crashes": [], "anrs": [], "hangs": [], "clipping": [], "process_dead": False}
        crash = self.adb.shell(["logcat", "-b", "crash", "-d"], timeout=30)
        if "FATAL EXCEPTION" in crash or "beginning of crash" in crash:
            ev["crashes"].append(crash[-4000:])
        events = self.adb.shell(["logcat", "-b", "events", "-d"], timeout=30)
        for line in events.splitlines():
            if ("am_anr" in line or "am_crash" in line) and self.a.package in line:
                ev["anrs"].append(line.strip()[:400])
        lastanr = self.adb.shell(["dumpsys", "activity", "lastanr"], timeout=30)
        if "ANR in" in lastanr and self.a.package in lastanr:
            ev["anrs"].append(lastanr[:800])
        pid = self.adb.shell(["pidof", self.a.package]).strip()
        ev["pid_alive"] = bool(pid)
        ev["process_dead"] = not bool(pid)
        if self.a.clipping_marker:
            pat = re.compile(self.a.clipping_marker, re.I)
            lg = self.adb.shell(["logcat", "-d", "-v", "time"], timeout=30)
            for line in lg.splitlines():
                if pat.search(line):
                    ev["clipping"].append(line.strip()[:400])
        return ev

    # --- Unity 统计（draw call / 三角形）
    def unity_stats(self):
        lg = self.adb.shell(["logcat", "-d", "-v", "time"], timeout=60)
        with open(os.path.join(self.raw, "logcat-full.txt"), "w", encoding="utf-8") as f:
            f.write(lg)
        stats = {}
        pats = {
            "draw_calls": r"Draw\s*Calls?\s*[:=]\s*(\d+)",
            "triangles": r"Triangles?\s*[:=]\s*(\d+)",
            "batches": r"Batches\s*[:=]\s*(\d+)",
            "vertices": r"Vertices\s*[:=]\s*(\d+)",
            "fps_reported": r"\bFPS\s*[:=]\s*([0-9.]+)",
        }
        for key, pat in pats.items():
            vals = [float(x) for x in re.findall(pat, lg)]
            if vals:
                stats[key] = int(max(vals)) if key != "fps_reported" else round(max(vals), 2)
        return stats

    # --- 单局
    def run_session(self, index):
        a = self.a
        self.log(f"第 {index}/{a.sessions} 局：启动 {a.package}")
        self.adb.shell(["am", "force-stop", a.package], timeout=20)
        time.sleep(1.0)
        launch = self.launch()

        # 持续落盘全量 logcat：结束时才 `logcat -d` 会被环形缓冲冲掉长测前半段，
        # 30 分钟 soak 的引擎帧日志必须边跑边写。
        stream_path = os.path.join(self.raw, f"logcat-stream-{index}.txt")
        stream_f = open(stream_path, "wb")
        lc_cmd = [self.adb.path]
        if self.adb.serial:
            lc_cmd += ["-s", self.adb.serial]
        lc_cmd += ["logcat", "-v", "time"]
        popen_kw = {"stdout": stream_f, "stderr": subprocess.STDOUT}
        if os.name == "nt":
            popen_kw["creationflags"] = getattr(subprocess, "CREATE_NO_WINDOW", 0)
        log_proc = subprocess.Popen(lc_cmd, **popen_kw)

        layer = None
        sf = self.adb.shell(["dumpsys", "SurfaceFlinger"], timeout=20)
        layer = find_layer(sf, a.package)
        ff = self.first_frame(a.first_frame_timeout)
        ff["am_start_w"] = launch

        mem_samples = []
        battery = []
        thermal = []
        events = {"crashes": [], "anrs": [], "hangs": [], "clipping": []}
        state = {"seen": set(), "deltas": [], "source": None}
        next_mem = 0.0
        next_cruise = 0.0
        t0 = time.time()
        last_frame_t = time.time()
        while True:
            elapsed = time.time() - t0
            if elapsed >= a.duration:
                break
            source, new = self.collect_frame_step(layer, state)
            if new:
                last_frame_t = time.time()
            if elapsed >= next_mem:
                s = self.sample_system(round(elapsed, 1))
                mem_samples.append(s)
                if s["battery"]:
                    battery.append({"t_s": s["t_s"], **s["battery"]})
                if s["thermal_c"]:
                    thermal.append({"t_s": s["t_s"], "values": s["thermal_c"]})
                next_mem = elapsed + a.mem_interval
            if a.cruise_command and elapsed >= next_cruise:
                self.adb.shell(a.cruise_command.split(), timeout=10)
                next_cruise = elapsed + a.cruise_interval
            time.sleep(a.poll_interval)

        # 循环可能在 next_mem 到达前退出（巡航 swipe 阻塞会拉长实际间隔），
        # 无条件补一个结束时刻样本，保证内存曲线覆盖到 duration 末尾。
        try:
            end_sample = self.sample_system(round(time.time() - t0, 1))
            if not mem_samples or end_sample["t_s"] - mem_samples[-1]["t_s"] >= 20:
                mem_samples.append(end_sample)
                if end_sample["battery"]:
                    battery.append({"t_s": end_sample["t_s"], **end_sample["battery"]})
                if end_sample["thermal_c"]:
                    thermal.append({"t_s": end_sample["t_s"], "values": end_sample["thermal_c"]})
        except Exception as e:  # 末点失败不影响主结论
            self.log(f"结束内存采样失败（忽略）：{e}")

        deltas = state["deltas"]
        source = state["source"]
        gfxinfo = self.gfxinfo_summary()
        # 卡死判定：采样窗口内长时间没有新帧
        if a.duration >= a.hang_timeout and deltas:
            stall = time.time() - last_frame_t
            if stall >= a.hang_timeout:
                events["hangs"].append(f"采样窗口末段 {round(stall, 1)}s 没有新帧（阈值 {a.hang_timeout}s）")
        elif a.duration >= 10 and not deltas:
            events["hangs"].append(f"整个采样窗口（{a.duration}s）没有采到任何帧：疑似卡死或应用未启动")
        # 收尾
        ev = self.collect_events()
        for k in ("crashes", "anrs", "clipping"):
            events[k] = ev[k]
        events["pid_alive"] = ev.get("pid_alive")
        stats = self.unity_stats()

        # 停止持续 logcat 并从完整日志解析引擎帧统计
        engine_perf = {}
        try:
            log_proc.terminate()
            try:
                log_proc.wait(timeout=5)
            except Exception:
                log_proc.kill()
            stream_f.close()
            with open(stream_path, "r", encoding="utf-8", errors="replace") as f:
                engine_perf = parse_engine_perf(f)
        except Exception as e:
            self.log(f"持续 logcat 收尾/解析失败（忽略）：{e}")

        # 系统记录的进程退出原因（区分崩溃、低内存查杀与外部 force-stop）
        exit_info_text = ""
        try:
            exit_info_text = self.adb.shell(
                ["dumpsys", "activity", "exit-info", a.package], timeout=30)
            with open(os.path.join(self.raw, "exit-info.txt"), "w", encoding="utf-8") as f:
                f.write(exit_info_text)
        except Exception:
            pass

        pid_trace = [{"t_s": m["t_s"], "pid": m.get("pid", "")} for m in mem_samples]
        pids = {p["pid"] for p in pid_trace if p["pid"]}
        pid_changed_in_window = len(pids) > 1

        fs = frame_stats(deltas)
        fs["source"] = source
        fs["gfxinfo"] = gfxinfo
        sess = {
            "index": index,
            "started_at": datetime.now().isoformat(timespec="seconds"),
            "duration_s": a.duration,
            "first_frame": ff,
            "frames": fs,
            "_deltas": deltas,
            "memory_samples": mem_samples,
            "battery": battery,
            "thermal": thermal,
            "events": events,
            "unity_stats": stats,
            "engine_perf": engine_perf,
            "pid_trace": pid_trace,
            "pid_changed_in_window": pid_changed_in_window,
        }
        with open(os.path.join(self.raw, f"session-{index}.json"), "w", encoding="utf-8") as f:
            json.dump(sess, f, ensure_ascii=False, indent=2)
        self.log(f"第 {index} 局：帧源={source} 帧数={fs.get('frames')} 平均fps={fs.get('avg_fps')} "
                 f"引擎窗={engine_perf.get('window_count')} 引擎fps中位={engine_perf.get('fps_median')} "
                 f"PID变化={pid_changed_in_window} 崩溃={len(events['crashes'])} ANR={len(events['anrs'])}")
        return sess


# ---------------------------------------------------------------- 报告
def build_report(data, args):
    dev = data["device"]
    is_emu = dev["is_emulator"]
    tier = args.tier
    budget = TIER_BUDGET.get(tier) if tier else None
    sess = data["sessions"]
    agg = data["summary"]

    def verdict_for(value, limit, cmp="ge"):
        """按数据性质保守判定：模拟器数据 → 未覆盖；缺值 → 未验证。"""
        if is_emu:
            return "未覆盖（模拟器数据，不作基线）"
        if value is None:
            return "未验证（未采到数据）"
        if limit is None:
            return "未验证（未声明设备档位）"
        ok = value >= limit if cmp == "ge" else value <= limit
        return "通过" if ok else f"未覆盖（实测 {value}，门槛 {limit}）"

    L = []
    L.append("# M1 性能报告（自动生成）")
    L.append("")
    L.append(f"- 生成时间：{data['generated_at']}")
    L.append(f"- 采集设备：`{dev['serial']}` {dev['manufacturer']} {dev['model']} "
             f"Android {dev['android']}（SDK {dev['sdk']}, ABI {dev['abi']}）")
    L.append(f"- 设备性质：**{'模拟器（AVD：' + dev.get('avd', '?') + '）' if is_emu else '真机'}**")
    L.append(f"- 应用包名：`{data['package']}`｜采集时长：{args.duration}s × {args.sessions} 局"
             f"｜内存采样间隔：{args.mem_interval}s")
    L.append("")
    if is_emu:
        L.append("> **警告：本次数据来自 Android 模拟器（软件渲染 / 无真实硬件负载）。**")
        L.append("> 它只能证明采样脚本链路可用，**不能作为真机性能基线**，也不满足 M1 的帧率、")
        L.append("> 首屏、内存、30 分钟稳定性门槛。真机数据缺失前，相关验收项一律记为「未覆盖」。")
    else:
        L.append("> 本次数据来自真机。档位判定基于 `--tier` 声明的档位；未声明档位时相关项记「未验证」。")
    L.append("")

    L.append("## 1. M1 验收项对照")
    L.append("")
    L.append("| 验收项 | 门槛 | 实测 | 判定 |")
    L.append("| --- | --- | --- | --- |")
    fr = agg["frames"]
    if tier:
        b = budget
        L.append(f"| 平均帧率（{TIER_NAME[tier]}） | ≥{b['fps']} fps | {fr.get('avg_fps')} fps | "
                 f"{verdict_for(fr.get('avg_fps'), b['fps'])} |")
        L.append(f"| 首屏时间（{TIER_NAME[tier]}冷启动） | ≤{b['coldstart']} s | {agg.get('first_frame_s')} s | "
                 f"{verdict_for(agg.get('first_frame_s'), b['coldstart'], 'le')} |")
        L.append(f"| Draw call（{TIER_NAME[tier]}） | ≤{b['drawcall']} | {agg.get('draw_calls')} | "
                 f"{verdict_for(agg.get('draw_calls'), b['drawcall'], 'le')} |")
        L.append(f"| 同屏三角形（{TIER_NAME[tier]}） | ≤{b['tris']:,} | {agg.get('triangles')} | "
                 f"{verdict_for(agg.get('triangles'), b['tris'], 'le')} |")
        L.append(f"| 内存 PSS（{TIER_NAME[tier]}） | ≤{b['mem_mb']} MB | {agg.get('peak_mem_mb')} MB | "
                 f"{verdict_for(agg.get('peak_mem_mb'), b['mem_mb'], 'le')} |")
    else:
        L.append(f"| 平均帧率 | 中端 ≥45 / 低档 ≥30 fps | {fr.get('avg_fps')} fps | {verdict_for(fr.get('avg_fps'), None)} |")
        L.append(f"| 首屏时间 | ≤8 s（中端） | {agg.get('first_frame_s')} s | {verdict_for(agg.get('first_frame_s'), None, 'le')} |")
        L.append(f"| Draw call | ≤600 / ≤300 / ≤150 | {agg.get('draw_calls')} | {verdict_for(agg.get('draw_calls'), None, 'le')} |")
        L.append(f"| 同屏三角形 | ≤2.5M / ≤800k / ≤300k | {agg.get('triangles')} | {verdict_for(agg.get('triangles'), None, 'le')} |")
        L.append(f"| 内存 PSS | ≤2.5 GB / ≤1.2 GB / ≤700 MB | {agg.get('peak_mem_mb')} MB | {verdict_for(agg.get('peak_mem_mb'), None, 'le')} |")
    L.append(f"| 1% low 帧率 | ≥目标帧率 80%（建议） | {fr.get('p1_low_fps')} fps | "
             f"{verdict_for(fr.get('p1_low_fps'), (budget['fps'] * 0.8) if budget else None)} |")
    L.append(f"| 连续 30 分钟不崩 | 不崩 | 实测连续 {agg.get('continuous_minutes')} 分钟 | "
             f"{'未覆盖（未跑满 30 分钟）' if (agg.get('continuous_minutes') or 0) < 30 else ('通过' if not agg.get('crashes') else '未覆盖（有崩溃）')} |")
    L.append(f"| 连续 10 局无崩溃/卡死/穿模 | 0 事件 | 局数 {args.sessions}，崩溃 {agg.get('crashes')}，"
             f"ANR {agg.get('anrs')}，卡死 {agg.get('hangs')}，穿模 {agg.get('clipping')} | "
             f"{'未覆盖（局数不足 10）' if args.sessions < 10 else ('通过' if agg.get('event_total') == 0 else '未覆盖（有事件）')} |")
    L.append("")

    L.append("## 2. 帧率明细")
    L.append("")
    L.append(f"- 数据来源：{fr.get('source') or '未取到'}（SurfaceFlinger 图层时间戳优先，回退 gfxinfo framestats）")
    L.append(f"- 采样帧数：{fr.get('frames')}｜平均 {fr.get('avg_fps')} fps｜最低 {fr.get('min_fps')} fps"
             f"｜1% low {fr.get('p1_low_fps')} fps｜平均帧时 {fr.get('avg_frame_ms')} ms"
             f"｜p99 帧时 {fr.get('p99_frame_ms')} ms｜卡顿比 {fr.get('jank_ratio')}")
    L.append("")
    L.append("| 局 | 帧数 | 平均 fps | 1% low | 最低 fps | 平均帧时 ms | 卡顿比 |")
    L.append("| --- | --- | --- | --- | --- | --- | --- |")
    for s in sess:
        f = s["frames"]
        L.append(f"| {s['index']} | {f.get('frames')} | {f.get('avg_fps')} | {f.get('p1_low_fps')} | "
                 f"{f.get('min_fps')} | {f.get('avg_frame_ms')} | {f.get('jank_ratio')} |")
    L.append("")

    L.append("## 3. 内存曲线（每采样点）")
    L.append("")
    L.append("| 局 | t(s) | PSS MB | RSS MB | Java MB | Native MB | 电量% | 温度°C |")
    L.append("| --- | --- | --- | --- | --- | --- | --- | --- |")
    for s in sess:
        for m in s["memory_samples"]:
            mem = m["memory"]
            temp = (m["thermal_c"] or [None])[-1]
            if temp is None:
                temp = m["battery"].get("temp_c")
            L.append(f"| {s['index']} | {m['t_s']} | {round(mem.get('pss_kb', 0) / 1024, 1)} | "
                     f"{round(mem.get('rss_kb', 0) / 1024, 1)} | {round(mem.get('java_kb', 0) / 1024, 1)} | "
                     f"{round(mem.get('native_kb', 0) / 1024, 1)} | {m['battery'].get('level_pct')} | "
                     f"{temp} |")
    L.append("")
    L.append("> 内存门禁是「连续 30 分钟每 5 分钟采样后无持续增长且不崩」。单次采样看不出泄漏，")
    L.append("> 需要把 `--duration` 提到 1800 再采一次，并且必须是真机。")
    L.append("")

    L.append("## 4. 首屏时间测量方法与误差来源")
    L.append("")
    L.append("本脚本同时采三种口径，报告里取 `am start -W` 的 WaitTime 为主口径：")
    L.append("")
    L.append("1. **`am start -W` 的 `WaitTime`（主口径）**：系统从发出启动 Intent 到认为应用首帧已绘制的等待时间，")
    L.append("   与系统时钟无关，重复性好。误差来源：① 只反映 Activity 窗口首帧，Unity 的引擎初始化与")
    L.append("   场景加载可能仍未完成（对 Unity 常偏乐观）；② 首次启动的 dex/资源加载会拉长后续启动；")
    L.append("   ③ 设备温度与后台进程会引入秒级抖动 —— 故验收要求「测 5 次取中位数」。")
    L.append("2. **SurfaceFlinger 图层首帧（交叉校验）**：应用图层第一次出现 present 时间戳，")
    L.append("   与 `/proc/uptime` 同为单调时钟，不受宿主与设备时钟偏差影响。误差来源：Unity 首帧可能是")
    L.append("   加载页或黑帧，早于真正可交互画面。")
    L.append("3. **logcat 应用侧标记（可选）**：`--first-frame-marker` 指定正则，命中即认为首帧。")
    L.append("   需要应用侧打印标记（当前 M1 包未打印时该项留空）。")
    L.append("")
    L.append(f"本次结果：`am start -W` = {data['summary'].get('am_start_w')}；"
             f"首屏取值 = {data['summary'].get('first_frame_s')} s（来源：{data['summary'].get('first_frame_source')}）；"
             f"logcat 标记 = {data['summary'].get('first_frame_marker') or '未命中'}")
    L.append("")
    L.append("> `am start -W` 的 WaitTime 与 SurfaceFlinger 首帧若都取到且相差明显，说明引擎首帧早于系统判定；")
    L.append("> 报告里的「首屏取值」优先取 SurfaceFlinger 首帧，没有才回退 WaitTime。")
    L.append("")

    L.append("## 5. 稳定性与异常事件")
    L.append("")
    L.append(f"- 崩溃（logcat crash buffer）：{agg.get('crashes')}｜ANR：{agg.get('anrs')}｜"
             f"卡死：{agg.get('hangs')}｜穿模：{agg.get('clipping')}")
    L.append(f"- 采集结束时应用进程是否存活：{agg.get('pid_alive')}")
    L.append("")
    for s in sess:
        ev = s["events"]
        if any(ev[k] for k in ("crashes", "anrs", "hangs", "clipping")):
            L.append(f"<details><summary>第 {s['index']} 局事件明细</summary>")
            L.append("")
            for k in ("crashes", "anrs", "hangs", "clipping"):
                for item in ev[k]:
                    L.append(f"- **{k}**：{item[:600]}")
            L.append("")
            L.append("</details>")
            L.append("")
    if not agg.get("event_total"):
        L.append("本次未记录到崩溃 / ANR / 卡死 / 穿模事件。**注意：局数不足 10、时长不足 30 分钟时，")
        L.append("这不等于「连续 10 局无崩溃」或「连续 30 分钟不崩」已通过，只能说明本次窗口内没发生。**")
        L.append("")

    L.append("## 6. 结论")
    L.append("")
    if is_emu:
        L.append("- 本次为模拟器短时采集，**仅验证采样脚本链路可用**；")
        L.append("- 真机帧率 / 首屏 / 内存 / 30 分钟稳定性 / 10 局稳定性**仍为未覆盖**，需要真机重跑：")
        L.append(f"  `python tools/m1-verify/perf_sampler.py --serial <真机序列号> --tier mid --duration 1800 --sessions 10`")
    else:
        L.append("- 数据来自真机，请对照第 1 节表格逐条核对门槛。")
    L.append("- draw call / 三角形依赖应用侧输出统计日志（Unity Profiler 统计或引擎台账），")
    L.append("  未输出时本项为「未验证」，不是 0。")
    L.append("")
    L.append("---")
    L.append(f"生成工具：`tools/m1-verify/perf_sampler.py`｜原始数据：`{os.path.relpath(data['raw_dir'], data['repo_root'])}`")
    L.append("")
    return "\n".join(L)


# ---------------------------------------------------------------- main
def main(argv=None):
    ap = argparse.ArgumentParser(
        description="M1 Android 性能采样器：连接设备 → 可选安装 → 启动应用 → 采集帧率/内存/首屏/稳定性 → 出 Markdown 报告",
        formatter_class=argparse.RawDescriptionHelpFormatter,
        epilog="示例：\n"
               "  python perf_sampler.py --serial emulator-5554 --duration 120 --mem-interval 30\n"
               "  python perf_sampler.py --serial <真机> --tier mid --apk game/Build/Android/ShenzhenEbikeSim.apk --install --duration 1800 --sessions 10\n")
    ap.add_argument("--serial", help="adb 设备序列号（adb devices 里那一列）；缺省用唯一在线设备")
    ap.add_argument("--package", default=PKG_DEFAULT, help="应用包名（默认 %(default)s）")
    ap.add_argument("--activity", default=ACTIVITY_DEFAULT, help="启动 Activity（默认 %(default)s）")
    ap.add_argument("--apk", help="要安装的 APK 路径；给了且 --install 才安装")
    ap.add_argument("--install", action="store_true", help="采集前先 adb install -r 安装 APK")
    ap.add_argument("--duration", type=float, default=60, help="每局采集时长（秒，默认 %(default)s）")
    ap.add_argument("--sessions", type=int, default=1, help="连跑局数（默认 %(default)s；10 局稳定性用 10）")
    ap.add_argument("--mem-interval", type=float, default=300, help="内存/电池/温度采样间隔（秒，默认 %(default)s）")
    ap.add_argument("--poll-interval", type=float, default=2.0, help="帧采样轮询间隔（秒，默认 %(default)s）")
    ap.add_argument("--hang-timeout", type=float, default=10.0, help="卡死判定：无新帧超过该秒数记一次卡死（默认 %(default)s）")
    ap.add_argument("--first-frame-timeout", type=float, default=30, help="首帧等待上限（秒，默认 %(default)s）")
    ap.add_argument("--first-frame-marker", default=r"(first frame|首帧|scene loaded|start rendering)",
                    help="logcat 中首帧标记正则（默认 %(default)s）")
    ap.add_argument("--clipping-marker", default=r"(clipping|穿模|penetration|穿墙)",
                    help="logcat 中穿模事件标记正则（默认 %(default)s）")
    ap.add_argument("--cruise-command", help="模拟自动巡航的输入注入命令，例如 \"input swipe 500 1600 500 900 400\"")
    ap.add_argument("--cruise-interval", type=float, default=1.0, help="输入注入间隔（秒，默认 %(default)s）")
    ap.add_argument("--intent-url", help="用 VIEW 意图带 URL 启动（配合 --intent-action，用于浏览器类验证）")
    ap.add_argument("--intent-action", default="android.intent.action.VIEW", help="意图动作（默认 %(default)s）")
    ap.add_argument("--tier", choices=list(TIER_BUDGET), help="设备档位 high/mid/low；不声明则性能项记「未验证」")
    ap.add_argument("--adb", default=ADB_DEFAULT, help="adb 路径（默认 %(default)s）")
    ap.add_argument("--outdir", help="输出目录；缺省 验收/M1/性能采样/<时间戳>")
    ap.add_argument("--repo-root", help="仓库根目录（默认脚本上级两级）")
    args = ap.parse_args(argv)

    repo_root = os.path.abspath(args.repo_root or os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
    if not args.outdir:
        stamp = datetime.now().strftime("%Y%m%d-%H%M%S")
        args.outdir = os.path.join(repo_root, "验收", "M1", "性能采样", stamp)
    os.makedirs(args.outdir, exist_ok=True)

    adb_path = args.adb
    if not (adb_path and os.path.exists(adb_path)):
        found = shutil.which("adb")
        if found:
            adb_path = found
        elif os.path.exists(ADB_DEFAULT):
            adb_path = ADB_DEFAULT
        else:
            print("找不到 adb，请用 --adb 指定路径", file=sys.stderr)
            return 2

    adb = Adb(adb_path, args.serial)
    rc, out, _ = adb.run(["devices"], timeout=30)
    devices = [l.split()[0] for l in out.splitlines()[1:] if l.strip() and l.strip().endswith("device")]
    if not devices:
        print("没有处于 device 状态的设备（adb devices 为空）。请先启动模拟器或插上真机。", file=sys.stderr)
        print(out, file=sys.stderr)
        return 3
    if not args.serial:
        if len(devices) > 1:
            print(f"有多台设备 {devices}，请用 --serial 指定", file=sys.stderr)
            return 3
        adb.serial = devices[0]
        print(f"自动选择设备 {adb.serial}")
    if args.serial and args.serial not in devices:
        print(f"设备 {args.serial} 不在线，在线设备：{devices}", file=sys.stderr)
        return 3

    dev = device_info(adb)
    print(f"设备：{dev['manufacturer']} {dev['model']} Android {dev['android']} / "
          f"{'模拟器' if dev['is_emulator'] else '真机'}")

    if args.install:
        if not args.apk or not os.path.exists(args.apk):
            print("--install 需要有效的 --apk 路径", file=sys.stderr)
            return 2
        rc, out, err = adb.run(["install", "-r", args.apk], timeout=600)
        text = (out + err).strip()
        print("安装：", text[-500:])
        if rc != 0:
            if "NO_MATCHING_ABIS" in text:
                abis = adb.shell(["getprop", "ro.product.cpu.abilist"]).strip()
                print("\n[阻塞] APK 的原生库架构与设备不匹配。", file=sys.stderr)
                print(f"       设备支持 ABI：{abis}", file=sys.stderr)
                print("       处理办法：① 用真机；② 把 Android 构建设为同时包含 arm64-v8a（Player Settings → "
                      "Target Architectures 勾 ARM64）后重出包。", file=sys.stderr)
            print("安装失败，终止采集", file=sys.stderr)
            return 4
    else:
        installed = adb.shell(["pm", "list", "packages", args.package]).strip()
        if args.package not in installed:
            print(f"设备上没装 {args.package}（可加 --install --apk <路径> 自动安装）", file=sys.stderr)
            return 2

    sampler = Sampler(args, adb)
    sessions = []
    for i in range(1, args.sessions + 1):
        sessions.append(sampler.run_session(i))

    all_deltas = []
    peak_mem = 0
    crashes = anrs = hangs = clipping = 0
    first_frame_s = None
    ff_source = None
    pid_alive = None
    am_w = None
    marker = None
    draw_calls = triangles = None
    for s in sessions:
        for m in s["memory_samples"]:
            peak_mem = max(peak_mem, round(m["memory"].get("pss_kb", 0) / 1024, 1))
        crashes += len(s["events"]["crashes"])
        anrs += len(s["events"]["anrs"])
        hangs += len(s["events"]["hangs"])
        clipping += len(s["events"]["clipping"])
        pid_alive = s["events"].get("pid_alive")
        ff = s["first_frame"]
        am_w = ff.get("am_start_w") or {}
        wait_ms = am_w.get("wait_time_ms")
        cand = ff.get("sf_first_frame_s")
        src = "SurfaceFlinger 图层首帧"
        if not cand:
            cand = wait_ms / 1000.0 if wait_ms else None
            src = "am start -W 的 WaitTime"
        if cand and (first_frame_s is None or cand < first_frame_s):
            first_frame_s = cand
            ff_source = src
        if marker is None:
            marker = ff.get("logcat_marker")
        st = s["unity_stats"]
        ep = s.get("engine_perf") or {}
        draw_calls = st.get("draw_calls") or ep.get("draw_calls_max") or draw_calls
        triangles = st.get("triangles") or ep.get("triangles_max") or triangles

    # 合并所有局的帧间隔做总体统计
    merged = []
    for s in sessions:
        merged += s.get("_deltas", [])
    summary_frames = {}
    if merged:
        summary_frames = frame_stats(merged)
        summary_frames["source"] = sessions[0]["frames"].get("source")
    else:
        # 没有原始间隔时退回逐局平均
        fps_vals = [s["frames"]["avg_fps"] for s in sessions if s["frames"].get("avg_fps")]
        if fps_vals:
            summary_frames = {
                "frames": sum(s["frames"].get("frames", 0) for s in sessions),
                "avg_fps": round(sum(fps_vals) / len(fps_vals), 2),
                "p1_low_fps": min(s["frames"].get("p1_low_fps") for s in sessions if s["frames"].get("p1_low_fps")),
                "min_fps": min(s["frames"].get("min_fps") for s in sessions if s["frames"].get("min_fps")),
                "avg_frame_ms": round(sum(s["frames"].get("avg_frame_ms") or 0 for s in sessions) / len(sessions), 2),
                "p99_frame_ms": max(s["frames"].get("p99_frame_ms") or 0 for s in sessions),
                "jank_ratio": round(sum(s["frames"].get("jank_ratio") or 0 for s in sessions) / len(sessions), 4),
                "source": sessions[0]["frames"].get("source"),
            }

    continuous_minutes = round(args.duration * args.sessions / 60.0, 1)
    data = {
        "tool": "tools/m1-verify/perf_sampler.py",
        "generated_at": datetime.now().isoformat(timespec="seconds"),
        "package": args.package,
        "device": dev,
        "params": vars(args),
        "raw_dir": sampler.raw,
        "repo_root": repo_root,
        "sessions": sessions,
        "summary": {
            "frames": summary_frames,
            "first_frame_s": first_frame_s,
            "first_frame_source": ff_source,
            "pid_alive": pid_alive,
            "am_start_w": am_w,
            "first_frame_marker": marker,
            "peak_mem_mb": peak_mem,
            "draw_calls": draw_calls,
            "triangles": triangles,
            "crashes": crashes,
            "anrs": anrs,
            "hangs": hangs,
            "clipping": clipping,
            "event_total": crashes + anrs + hangs + clipping,
            "continuous_minutes": continuous_minutes,
            "is_emulator": dev["is_emulator"],
            "tier": args.tier,
            "pid_changed_in_window": any(s.get("pid_changed_in_window") for s in sessions),
            "engine": [
                {k: v for k, v in (s.get("engine_perf") or {}).items()
                 if k not in ("windows", "aggs60")}
                for s in sessions
            ],
        },
    }
    json_path = os.path.join(args.outdir, "m1-perf-data.json")
    dump = dict(data)
    dump["sessions"] = [{k: v for k, v in s.items() if k != "_deltas"} for s in sessions]
    with open(json_path, "w", encoding="utf-8") as f:
        json.dump(dump, f, ensure_ascii=False, indent=2)
    md = build_report(data, args)
    md_path = os.path.join(args.outdir, "m1-perf-report.md")
    with open(md_path, "w", encoding="utf-8", newline="\n") as f:
        f.write(md)
    print("\n已生成：")
    print("  " + md_path)
    print("  " + json_path)
    print("  " + sampler.raw)
    return 0


if __name__ == "__main__":
    sys.exit(main())
