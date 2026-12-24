#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""Android 触控闭环 + 3D 渲染联合验证（诚实口径，2026-12-23 重写）。

修正上一版脚本的三处失真：
1) C# 打印 `rects GUI/ADB pixels: throttleCenter=(...)` 而脚本匹配 `rects throttle=(x,y,s)`，
   正则永远匹配不上；现解析 C# 显式输出的 `throttleRect=(x0,y0,x1,y1)` 等矩形并按屏幕尺寸换算。
2) 杀本机 `adb shell input swipe` 进程不会结束模拟器内的 `input` 进程，导致松手后仍在加速；
   现优先用 `input motionevent DOWN/UP` 显式收发事件并检查 logcat 的 `[TouchButton] throttleEdge`
   按下/松开边沿日志，兜底短脉冲 swipe 也在释放时执行 `pkill -9 input`。
3) 上一版 `pass` 只等于 `touchLoopPass`，3D 全白（uniform 超 256 链接失败）也能判过；
   现 `pass` 必须同时满足触控闭环、0 uniform/GLSL 链接错误、按键按下变绿像素验证、
   多区域 3D 视口非纯白、触控键不压速度表/油门、无致命崩溃。

隐私规则：
- 原始完整 logcat 只写到 `<out>/raw/logcat-full-raw.txt`（仓库 .gitignore 已忽略 `验收/**/raw/`）；
- 非 raw 目录只写白名单过滤后的摘要 `logcat-summary.txt`，且每行写入前经过 `verify_no_secrets.scan_text`
  过滤，保证 0 凭据/PII 命中。
- 脚本退出码：pass=True 为 0，否则为 1。
"""
from __future__ import annotations

import argparse
import io
import json
import pathlib
import re
import subprocess
import sys
import threading
import time
from datetime import datetime

from PIL import Image, ImageStat

REPO_ROOT = pathlib.Path(__file__).resolve().parent.parent
sys.path.insert(0, str(REPO_ROOT / "tools"))
import verify_no_secrets  # noqa: E402

PKG = "com.szdq.shenzhenebike"
ACTIVITY = PKG + "/com.unity3d.player.UnityPlayerActivity"
DEFAULT_ADB = r"D:\Androidsdk\platform-tools\adb.exe"
INST_POLICY_TAG = "[GpuInstancingPolicy]"

RECTS_RE = re.compile(
    r"\[TouchControls\] rects guiPx screen=\((\d+),(\d+)\) "
    r"throttleRect=\((\d+),(\d+),(\d+),(\d+)\) "
    r"brakeRect=\((\d+),(\d+),(\d+),(\d+)\) "
    r"leftRect=\((\d+),(\d+),(\d+),(\d+)\) "
    r"rightRect=\((\d+),(\d+),(\d+),(\d+)\) "
    r"shopRect=\((\d+),(\d+),(\d+),(\d+)\)"
)
TELEMETRY_RE = re.compile(
    r"\[TouchTelemetry\]\s+throttle=1\s+speedKmh=([0-9.]+)\s+distM=([0-9.]+)\s+battery=([0-9.]+)\s+cityActive=(True|False)"
)
EDGE_RE = re.compile(r"\[TouchButton\] throttleEdge down=([01])\b")

SUMMARY_WHITELIST = re.compile(
    r"(Tuanjie|TouchControls|TouchButton|TouchTelemetry|GpuInstancingPolicy|CinematicLook|"
    r"\[Quality\]|\[MenuP10\]|FATAL EXCEPTION|AndroidRuntime|GLSL|uniform|SIGSEGV|SIGTRAP)",
    re.I,
)
UNIFORM_EXCEED_RE = re.compile(r"active uniforms exceed|uniform.*exceed|exceed.*GL_MAX_.*UNIFORM", re.I)
SHADER_LINK_ERR_RE = re.compile(r"GLSL link error|Shader error in|Shader.*link failed", re.I)
FATAL_CRASH_RE = re.compile(r"FATAL EXCEPTION|Fatal signal \d+|\bsignal 11 \(SIGSEGV\)|\bsignal 4 \(SIGILL\)|\bsignal 5 \(SIGTRAP\)")


def rects_overlap(a, b) -> bool:
    ox = max(0, min(a[2], b[2]) - max(a[0], b[0]))
    oy = max(0, min(a[3], b[3]) - max(a[1], b[1]))
    return ox > 0 and oy > 0


def pad_patch_rgb(img: Image.Image, rect) -> list:
    x0, y0, x1, y1 = rect
    w = x1 - x0
    s = max(0.5, w / 146.0)
    bx0 = int(round(x0 + 10 * s))
    by0 = int(round(y0 + 10 * s))
    bx1 = int(round(x0 + 24 * s))
    by1 = int(round(y0 + 24 * s))
    crop = img.crop((bx0, by0, max(bx0 + 2, bx1), max(by0 + 2, by1))).convert("RGB")
    st = ImageStat.Stat(crop)
    return [round(v, 2) for v in st.mean]


def viewport_nonwhite_stats(img: Image.Image) -> dict:
    """在避开 HUD 面板的 6 个 3D 视口位置采样均值与标准差，识别纯白 3D。"""
    w, h = img.size
    centers = [
        (0.50, 0.16),
        (0.50, 0.30),
        (0.38, 0.24),
        (0.62, 0.24),
        (0.33, 0.38),
        (0.67, 0.38),
    ]
    patches = []
    good = 0
    for cx, cy in centers:
        px, py = int(w * cx), int(h * cy)
        box = (max(0, px - 20), max(0, py - 20), min(w, px + 20), min(h, py + 20))
        crop = img.crop(box).convert("L")
        st = ImageStat.Stat(crop)
        mean_l = round(st.mean[0], 2)
        std_l = round(st.stddev[0], 2)
        nonwhite = (mean_l < 248.0) or (std_l > 4.0)
        if nonwhite:
            good += 1
        patches.append({"center": [cx, cy], "meanLuma": mean_l, "stdLuma": std_l, "nonWhite": nonwhite})
    return {"goodPatchCount": good, "totalPatches": len(patches), "pass": good >= 4, "patches": patches}


class LogcatCollector:
    """基于周期性 `adb logcat -d` 快照 + 全行去重的健壮采集器：
    不再依赖一条长连接 `adb logcat` 管道（实测 emulator 在 08:14:21 管道静默 EOF 导致丢后段日志），
    改为每 2.5s dump 增量缓冲并合并去重，adbd 瞬断后下一轮自动恢复，原始落盘实时 flush。
    原始未脱敏文件仍只写入 gitignored 的 raw/ 目录。"""

    def __init__(self, adb: str, serial: str = ""):
        self.adb = adb
        self.serial = serial
        self.lines = []
        self.lock = threading.Lock()
        self._stop = False
        self._seen = set()
        self._fh = None
        self.proc = None
        self._thread = None

    def _base_cmd(self):
        return [self.adb] + (["-s", self.serial] if self.serial else [])

    def start(self, raw_dir: pathlib.Path):
        raw_dir.mkdir(parents=True, exist_ok=True)
        raw_path = raw_dir / "logcat-full-raw.txt"
        self._fh = open(raw_path, "wb", buffering=0)
        self._thread = threading.Thread(target=self._poll_loop, daemon=True)
        self._thread.start()

    def _poll_loop(self):
        # 先把环形缓冲调大到 16MB，降低高负载日志冲刷丢失概率（设备不支持则忽略）
        try:
            subprocess.run(self._base_cmd() + ["logcat", "-G", "16M"], capture_output=True, timeout=10)
        except Exception:
            pass
        while not self._stop:
            try:
                r = subprocess.run(self._base_cmd() + ["logcat", "-d", "-v", "threadtime", "-t", "12000"],
                                   capture_output=True, timeout=20)
                text = r.stdout.decode("utf-8", "replace")
                new_lines = []
                for raw_line in text.splitlines():
                    line = raw_line.rstrip("\r")
                    if not line or line in self._seen:
                        continue
                    self._seen.add(line)
                    new_lines.append(line)
                if new_lines:
                    with self.lock:
                        # dump -t N 自带时间顺序，追加到列表尾部；若与上次尾部有时间回退，仅保证新行被收录
                        self.lines.extend(new_lines)
                        if len(self.lines) > 400000:
                            self.lines = self.lines[-300000:]
                        for ln in new_lines:
                            try:
                                self._fh.write((ln + "\n").encode("utf-8"))
                            except Exception:
                                pass
            except Exception:
                pass
            # 分片 sleep 便于 stop() 快速退出
            for _ in range(25):
                if self._stop:
                    return
                time.sleep(0.1)

    def snapshot(self):
        with self.lock:
            return list(self.lines)

    def stop(self):
        self._stop = True
        if self._thread is not None:
            self._thread.join(timeout=6)
        try:
            if self._fh is not None:
                self._fh.close()
        except Exception:
            pass
        self._fh = None


def write_summary_log(lines, out_dir: pathlib.Path) -> str:
    rel_name = "logcat-summary.txt"
    kept = []
    dropped_secret = 0
    for line in lines:
        if not SUMMARY_WHITELIST.search(line):
            continue
        if verify_no_secrets.scan_text(rel_name, line):
            dropped_secret += 1
            continue
        kept.append(line)
    out_path = out_dir / rel_name
    text = "\n".join(kept) + ("\n" if kept else "")
    with open(out_path, "w", encoding="utf-8", newline="\n") as f:
        f.write(text)
    return "%s lines=%d droppedBySecretScan=%d" % (rel_name, len(kept), dropped_secret)


def find_teal_button(img: Image.Image):
    """在右半屏找青色「01 开始骑行」按钮像素簇，返回 (x, y, count) 或 None。

    实测 Android 1280x720 主菜单按钮填充均值为 RGB≈(115,222,214)（旧阈值 r<75 会把整个按钮滤掉返回 None，
    实测 Pass 2 菜单图旧阈值返回 None、新阈值 1686 像素中心 (1020,200)，与几何中心 (1022,201) 一致）。
    """
    rgb = img.convert("RGB")
    w, h = rgb.size
    target_w = 320
    scale = target_w / float(w)
    small = rgb.resize((target_w, max(1, int(round(h * scale)))))
    sw, sh = small.size
    pts = []
    pix = small.load()
    for yy in range(0, sh):
        for xx in range(int(sw * 0.52), int(sw * 0.94)):
            r, g, b = pix[xx, yy]
            if r < 155 and g > 175 and b > 165 and (g - r) > 60:
                pts.append((xx, yy))
    if len(pts) < 70:
        return None
    xs = sorted(p[0] for p in pts)
    ys = sorted(p[1] for p in pts)
    mx = xs[len(xs) // 2]
    my = ys[len(ys) // 2]
    # 只在主菜单第 1 项「开始骑行」应有的纵向带内接受（y < 0.48h），避免把下方其它青色元素当按钮
    cy = int(round(my / scale))
    if cy > h * 0.48:
        return None
    return int(round(mx / scale)), cy, len(pts)


def main() -> int:
    parser = argparse.ArgumentParser(description="Android 触控与 3D 联合验证（诚实 pass 口径）")
    parser.add_argument("--adb", default=DEFAULT_ADB)
    parser.add_argument("--apk", default=str(REPO_ROOT / "game" / "Build" / "Android-60fix" / "ShenzhenEbikeSim-arm64-x86_64.apk"))
    parser.add_argument("--out", default="", help="输出目录；默认写入 验收/Android/触控与3D验证-时间戳")
    parser.add_argument("--menu-timeout", type=float, default=360.0)
    parser.add_argument("--serial", default="", help="指定 ADB 设备序列号（如 emulator-5554），默认空表示单设备默认行为")
    parser.add_argument("--skip-install", action="store_true")
    args = parser.parse_args()

    ts = datetime.now().strftime("%Y%m%d-%H%M%S")
    out_dir = pathlib.Path(args.out) if args.out else (REPO_ROOT / "验收" / "Android" / ("触控与3D验证-" + ts))
    if not out_dir.is_absolute():
        out_dir = REPO_ROOT / out_dir
    out_dir.mkdir(parents=True, exist_ok=True)
    raw_dir = out_dir / "raw"

    adb = args.adb

    def run_adb(*cmd, timeout=60):
        base = [adb] + (["-s", args.serial] if args.serial else [])
        r = subprocess.run(base + list(cmd), capture_output=True, timeout=timeout)
        return (r.stdout or b"").decode("utf-8", "replace") + (r.stderr or b"").decode("utf-8", "replace")

    def cap_image(path):
        try:
            base = [adb] + (["-s", args.serial] if args.serial else [])
            r = subprocess.run(base + ["exec-out", "screencap", "-p"], capture_output=True, timeout=90)
            if r.returncode == 0 and len(r.stdout) > 1000:
                img = Image.open(io.BytesIO(r.stdout)).convert("RGB")
                if path is not None:
                    img.save(str(path), format="PNG")
                return img
        except Exception as e:
            print("[WARN] screencap failed: %s" % e, flush=True)
        return None

    rep = {
        "generatedAt": datetime.now().isoformat(timespec="seconds"),
        "apk": args.apk,
        "serial": args.serial,
        "outDir": str(out_dir),
        "checks": {},
        "pass": False,
        "touchLoopPass": False,
        "render3dPass": False,
        "fatal": None,
    }
    collector = LogcatCollector(adb, args.serial)
    t0 = time.time()

    try:
        run_adb("wait-for-device", timeout=30)
        if not args.skip_install:
            apk_p = pathlib.Path(args.apk)
            if not apk_p.is_file():
                raise RuntimeError("APK not found: %s" % apk_p)
            print("[1/5] Installing APK %s (%d bytes)..." % (apk_p, apk_p.stat().st_size), flush=True)
            inst = run_adb("install", "-r", "-t", str(apk_p), timeout=300)
            rep["installResult"] = inst.strip()[-500:]
            print(inst.strip()[-300:], flush=True)
            if "Success" not in inst:
                raise RuntimeError("adb install did not report Success")

        run_adb("shell", "settings", "put", "global", "stay_on_while_plugged_in", "3")
        run_adb("shell", "settings", "put", "system", "screen_off_timeout", "1800000")
        run_adb("shell", "wm", "dismiss-keyguard")
        run_adb("shell", "input", "keyevent", "224")
        run_adb("shell", "am", "force-stop", PKG)
        run_adb("logcat", "-c")
        collector.start(raw_dir)

        help_txt = run_adb("shell", "input", timeout=15)
        motion_supported = "motionevent" in help_txt.lower()
        rep["inputMotionEventSupported"] = motion_supported
        print("[2/5] Launching %s (motionevent supported=%s)..." % (ACTIVITY, motion_supported), flush=True)
        run_adb("shell", "am", "start", "-n", ACTIVITY)

        rects_match = None
        menu_ready_at = None
        menu_taps = 0
        last_menu_tap_at = 0.0
        last_key_at = 0.0
        key_attempts = 0
        menu_png_saved = False
        rep["menuAttempts"] = []

        while time.time() - t0 < args.menu_timeout:
            time.sleep(5)
            lines = collector.snapshot()
            for line in reversed(lines[-8000:]):
                m = RECTS_RE.search(line)
                if m:
                    rects_match = m
                    break
            if rects_match:
                break

            text_tail = "\n".join(lines[-15000:])
            if "[MenuP10] main menu ready" in text_tail and menu_ready_at is None:
                menu_ready_at = time.time()
                rep["menuReadyElapsedSec"] = round(menu_ready_at - t0, 1)
                print("  menu ready log detected at %ss" % rep["menuReadyElapsedSec"], flush=True)

            if menu_ready_at is not None:
                now = time.time()
                # 一旦已触发开始骑行日志，立刻停止任何菜单点击/按键，绝不在 City 加载或已进入 City 时误触屏幕
                start_city_logged = "[MenuP10] start city" in text_tail
                if start_city_logged:
                    time.sleep(1.0)
                    continue
                # 玩家真实点击（GUI.Button 需要同一点先按下再松开）：600ms 原地 swipe 保证跨多个低帧率渲染帧；
                # 每次点之前必须当场截图确认「开始骑行」青色按钮仍在屏幕上（仍在主菜单），否则绝不点。
                if now - last_menu_tap_at >= 18.0 and menu_taps < 12 and (now - menu_ready_at) > 4.0:
                    img = cap_image(None)
                    if img is not None:
                        st = ImageStat.Stat(img.convert("L"))
                        if st.stddev[0] > 8.0 and not menu_png_saved:
                            img.save(str(out_dir / "01-android-主菜单.png"), format="PNG")
                            menu_png_saved = True
                        teal = find_teal_button(img)
                        if teal is not None:
                            tx_m, ty_m, cnt = teal
                            tap_mode = "longPress" if menu_taps % 2 == 0 else "swipe"
                            run_adb("shell", "input", "swipe", str(tx_m), str(ty_m), str(tx_m), str(ty_m), "600", timeout=15)
                            last_menu_tap_at = time.time()
                            menu_taps += 1
                            rep["menuAttempts"].append({"type": "tap-teal-600ms", "xy": [tx_m, ty_m], "clusterPx": cnt, "atSec": round(time.time() - t0, 1)})
                            print("  tapped teal start button (%d,%d) 600ms cluster=%d (attempt %d)" % (tx_m, ty_m, cnt, menu_taps), flush=True)
                # 菜单屏幕明示的快捷键：数字键 1 选择并开始骑行（KEYCODE_1 = 8），作为第二通道在点击间隔中穿插
                if (now - menu_ready_at) > 8.0 and (now - last_key_at) > 24.0 and key_attempts < 20:
                    run_adb("shell", "input", "keyevent", "8")
                    last_key_at = time.time()
                    key_attempts += 1
                    rep["menuAttempts"].append({"type": "keyevent-8", "atSec": round(time.time() - t0, 1)})
                    print("  sent menu shortcut keyevent 8 (KEYCODE_1, attempt %d)" % key_attempts, flush=True)

        rep["elapsedToCityRectsSec"] = round(time.time() - t0, 1)
        if rects_match is None:
            rep["fatal"] = "never reached City with touch layer rects"
            raise RuntimeError(rep["fatal"])

        print("[3/5] City rects detected at %ss. Parsing rects..." % rep["elapsedToCityRectsSec"], flush=True)
        g = [int(x) for x in rects_match.groups()]
        c_screen_w, c_screen_h = g[0], g[1]
        names = ["throttle", "brake", "left", "right", "shop"]
        c_rects = {}
        # 修复切片下标 bug：g[0],g[1] 是 screen w,h，第一个矩形从 g[2] 开始（旧写法从 g[1] 开始导致把 screen_h 当 x0、坐标整体错位）
        for i in range(5):
            c_rects[names[i]] = tuple(g[2 + i * 4: 6 + i * 4])

        # 2026-12-23 采样时机假阳性修正（第 5 次门禁实测暴露）：
        # logcat 出现 [TouchControls] rects 日志时，City 场景首帧可能尚未完成呈现，
        # SurfaceFlinger 仍输出上一帧主菜单残影（菜单深底 meanLuma~34 满足 mean_l<248，
        # 且油门框位置在菜单上是灰按钮 G~134，与按住油门 G~209 比较会产生按钮假阳性）。
        # 不放宽任何既有判据，只要求 02 采样前连续两帧（间隔 1.5s）确认油门框已是
        # 未按态绿色（G >= R+8 且非全白）且原 viewport_nonwhite_stats 通过；
        # 超时仍使用最后截图并由原判据自然判失败，同时新增第 12 项硬检查 cityPreHoldFrameConfirmed。
        t_ready_start = time.time()
        stable_hits = 0
        ready_attempts = 0
        img02 = None
        while time.time() - t_ready_start < 30.0:
            ready_attempts += 1
            cand = cap_image(None)
            if cand is not None:
                sw, sh = cand.size
                tr = (
                    c_rects["throttle"][0] * sw / float(max(1, c_screen_w)),
                    c_rects["throttle"][1] * sh / float(max(1, c_screen_h)),
                    c_rects["throttle"][2] * sw / float(max(1, c_screen_w)),
                    c_rects["throttle"][3] * sh / float(max(1, c_screen_h)),
                )
                cand_rgb = pad_patch_rgb(cand, tr)
                cand_view = viewport_nonwhite_stats(cand)
                if (cand_rgb[1] >= cand_rgb[0] + 8.0 and cand_rgb[1] < 235.0) and cand_view["pass"]:
                    stable_hits += 1
                else:
                    stable_hits = 0
                img02 = cand
                if stable_hits >= 2:
                    break
            time.sleep(1.5)
        rep["cityFrameReady"] = {
            "confirmed": stable_hits >= 2,
            "attempts": ready_attempts,
            "waitSec": round(time.time() - t_ready_start, 2),
        }
        if img02 is not None:
            img02.save(str(out_dir / "02-android-按住油门前.png"), format="PNG")
        if img02 is None:
            raise RuntimeError("Failed to capture City screenshot 02")
        scr_w, scr_h = img02.size
        rep["screenshotSize"] = [scr_w, scr_h]
        rep["csharpScreenSize"] = [c_screen_w, c_screen_h]

        def scale_rect(r):
            return (
                r[0] * scr_w / float(max(1, c_screen_w)),
                r[1] * scr_h / float(max(1, c_screen_h)),
                r[2] * scr_w / float(max(1, c_screen_w)),
                r[3] * scr_h / float(max(1, c_screen_h)),
            )

        rects = dict((k, scale_rect(r)) for k, r in c_rects.items())
        rep["rectsAdbPx"] = dict((k, [round(v, 1) for v in r]) for k, r in rects.items())

        overlap_pairs = []
        for i in range(len(names)):
            for j in range(i + 1, len(names)):
                if rects_overlap(rects[names[i]], rects[names[j]]):
                    overlap_pairs.append([names[i], names[j]])
        rep["overlapPairs"] = overlap_pairs
        rep["steerBandOk"] = (rects["left"][0] >= scr_w * 0.25) and (rects["right"][2] <= scr_w * 0.75)
        rects_nonoverlap = (len(overlap_pairs) == 0) and rep["steerBandOk"]
        rep["rectsNonOverlap"] = rects_nonoverlap

        pad_before = pad_patch_rgb(img02, rects["throttle"])
        view02 = viewport_nonwhite_stats(img02)
        rep["viewport02"] = view02

        tx = int(round((rects["throttle"][0] + rects["throttle"][2]) / 2.0))
        ty = int(round((rects["throttle"][1] + rects["throttle"][3]) / 2.0))
        rep["throttleTapXY"] = [tx, ty]

        def parse_hold_rows(sub_lines):
            rows = []
            for ln in sub_lines:
                m = TELEMETRY_RE.search(ln)
                if m:
                    rows.append({
                        "speedKmh": float(m.group(1)),
                        "distM": float(m.group(2)),
                        "battery": float(m.group(3)),
                        "cityActive": m.group(4) == "True",
                    })
            return rows

        start_idx = len(collector.snapshot())
        touch_mode = None
        pulse_proc = None

        def stop_pulses_and_remote_input():
            nonlocal pulse_proc
            if pulse_proc is not None:
                try:
                    pulse_proc.kill()
                except Exception:
                    pass
                pulse_proc = None
            try:
                run_adb("shell", "pkill", "-9", "input", timeout=10)
            except Exception:
                pass

        try:
            if motion_supported:
                out_down = run_adb("shell", "input", "motionevent", "DOWN", str(tx), str(ty), timeout=15)
                rep["motionDownOutput"] = out_down.strip()[:200]
                down_deadline = time.time() + 15.0
                while time.time() < down_deadline:
                    time.sleep(1.0)
                    sub = collector.snapshot()[start_idx:]
                    if any(m.group(1) == "1" for m in map(lambda s: EDGE_RE.search(s), sub) if m):
                        touch_mode = "motionevent"
                        break
                if touch_mode is None:
                    print("  motionevent DOWN did not produce throttleEdge down=1; switching to swipe pulses", flush=True)
                    stop_pulses_and_remote_input()
                    start_idx = len(collector.snapshot())

            if touch_mode is None:
                touch_mode = "swipe-pulses"

            rep["touchMode"] = touch_mode
            hold_begin = time.time()
            last_pulse = 0.0
            captured_mid = None
            view03 = None

            while True:
                elapsed_h = time.time() - hold_begin
                lines_now = collector.snapshot()
                sub_now = lines_now[start_idx:]
                rows_now = parse_hold_rows(sub_now)
                city_rows = [r for r in rows_now if r["cityActive"]]

                if touch_mode == "swipe-pulses":
                    if pulse_proc is None or pulse_proc.poll() is not None:
                        if time.time() - last_pulse >= 1.2:
                            base = [adb] + (["-s", args.serial] if args.serial else [])
                            pulse_proc = subprocess.Popen(
                                base + ["shell", "input", "swipe", str(tx), str(ty), str(tx), str(ty), "1000"],
                                stdout=subprocess.DEVNULL,
                                stderr=subprocess.DEVNULL,
                            )
                            last_pulse = time.time()

                if captured_mid is None and (len(city_rows) >= 4 or elapsed_h >= 14.0):
                    captured_mid = cap_image(out_dir / "03-android-按住油门中.png")
                    if captured_mid is not None:
                        view03 = viewport_nonwhite_stats(captured_mid)

                if (len(city_rows) >= 8 and elapsed_h >= 6.0) or elapsed_h >= 45.0:
                    break
                time.sleep(1.5)

            if captured_mid is None:
                captured_mid = cap_image(out_dir / "03-android-按住油门中.png")
                if captured_mid is not None:
                    view03 = viewport_nonwhite_stats(captured_mid)
        finally:
            rel_idx = len(collector.snapshot())
            print("[4/5] Releasing throttle and cleaning remote input processes...", flush=True)
            if touch_mode == "motionevent":
                try:
                    run_adb("shell", "input", "motionevent", "UP", str(tx), str(ty), timeout=15)
                except Exception as e:
                    rep["motionUpError"] = str(e)
            stop_pulses_and_remote_input()

        up_deadline = time.time() + 15.0
        up_edge_seen = False
        while time.time() < up_deadline:
            sub = collector.snapshot()[rel_idx:]
            if any(m.group(1) == "0" for m in map(lambda s: EDGE_RE.search(s), sub) if m):
                up_edge_seen = True
                break
            time.sleep(1.0)
        time.sleep(2.0)
        cap_image(out_dir / "04-android-松开油门后.png")

        print("[5/5] Evaluating honest pass criteria...", flush=True)
        all_lines = collector.snapshot()
        post_slice = all_lines[start_idx:rel_idx]
        hold_rows_all = parse_hold_rows(post_slice)
        hold_rows_city = [r for r in hold_rows_all if r["cityActive"]]
        down_edge_seen = any(m.group(1) == "1" for m in map(lambda s: EDGE_RE.search(s), post_slice) if m)

        max_speed = max([r["speedKmh"] for r in hold_rows_city]) if hold_rows_city else 0.0
        min_dist = min([r["distM"] for r in hold_rows_city]) if hold_rows_city else 0.0
        max_dist = max([r["distM"] for r in hold_rows_city]) if hold_rows_city else 0.0
        dist_gain = round(max_dist - min_dist, 2) if hold_rows_city else 0.0

        pad_during = pad_patch_rgb(captured_mid, rects["throttle"]) if captured_mid is not None else None
        button_green_ok = False
        if pad_during is not None:
            button_green_ok = (pad_during[1] > pad_before[1] + 10.0) and (pad_during[1] >= pad_during[0] + 12.0)
        rep["touchPadColorRGB"] = {"before": pad_before, "duringHold": pad_during}
        rep["buttonVisiblyGreenRendered"] = button_green_ok

        uniform_exceed_count = sum(1 for ln in all_lines if UNIFORM_EXCEED_RE.search(ln))
        shader_link_err_count = sum(1 for ln in all_lines if SHADER_LINK_ERR_RE.search(ln))
        policy_lines = [ln for ln in all_lines if INST_POLICY_TAG in ln]
        rep["gpuInstancingPolicyLinesSample"] = policy_lines[:5]
        rep["uniformExceedCount"] = uniform_exceed_count
        rep["shaderLinkErrorCount"] = shader_link_err_count

        no_fatal_exception = not any(FATAL_CRASH_RE.search(ln) for ln in all_lines)
        rep["noFatalException"] = no_fatal_exception
        rep["holdTelemetryCityCount"] = len(hold_rows_city)
        rep["holdTelemetryNonCityCount"] = len(hold_rows_all) - len(hold_rows_city)
        rep["maxSpeedKmhDuringHold"] = max_speed
        rep["distGainMDuringHold"] = dist_gain
        rep["touchDownEdgeSeen"] = down_edge_seen
        rep["touchUpEdgeSeen"] = up_edge_seen

        view03_pass = bool(view03 and view03["pass"])
        view02_pass = bool(view02["pass"])
        render3d_pass = (uniform_exceed_count == 0 and shader_link_err_count == 0 and view02_pass and view03_pass)
        touch_loop_pass = (
            down_edge_seen
            and up_edge_seen
            and len(hold_rows_city) >= 2
            and max_speed >= 3.0
            and dist_gain >= 1.0
            and button_green_ok
        )
        rep["render3dPass"] = render3d_pass
        rep["touchLoopPass"] = touch_loop_pass

        checks = {
            "reachedCityWithTouchLayer": True,
            "cityPreHoldFrameConfirmed": bool(rep.get("cityFrameReady", {}).get("confirmed", False)),
            "touchDownEdgeLogged": down_edge_seen,
            "touchUpEdgeLoggedAfterRelease": up_edge_seen,
            "vehicleMovedFromTouchThrottle": max_speed >= 3.0 and dist_gain >= 1.0 and len(hold_rows_city) >= 2,
            "buttonVisiblyGreenRendered": button_green_ok,
            "noUniformExceedErrors": uniform_exceed_count == 0,
            "noShaderLinkErrors": shader_link_err_count == 0,
            "cityViewport02NonWhite": view02_pass,
            "cityViewport03NonWhite": view03_pass,
            "rectsNonOverlapAndClearOfSpeedo": rects_nonoverlap,
            "noFatalException": no_fatal_exception,
        }
        rep["checks"] = checks
        rep["pass"] = all(checks.values())

    except Exception as e:
        rep["fatal"] = rep.get("fatal") or str(e)
        rep["pass"] = False
        print("[FATAL] %s" % e, flush=True)
    finally:
        collector.stop()
        lines_final = collector.snapshot()
        rep["summaryLogInfo"] = write_summary_log(lines_final, out_dir)
        rep["logcatTotalLines"] = len(lines_final)
        rep["totalElapsedSec"] = round(time.time() - t0, 1)
        rep_path = out_dir / "android-touch-telemetry-report.json"
        with open(rep_path, "w", encoding="utf-8", newline="\n") as f:
            json.dump(rep, f, ensure_ascii=False, indent=2)
        print(json.dumps({
            "report": str(rep_path),
            "pass": rep.get("pass"),
            "touchLoopPass": rep.get("touchLoopPass"),
            "render3dPass": rep.get("render3dPass"),
            "fatal": rep.get("fatal"),
            "maxSpeedKmhDuringHold": rep.get("maxSpeedKmhDuringHold"),
            "distGainMDuringHold": rep.get("distGainMDuringHold"),
            "uniformExceedCount": rep.get("uniformExceedCount"),
            "checks": rep.get("checks"),
        }, ensure_ascii=False, indent=2), flush=True)

    return 0 if rep.get("pass") else 1


if __name__ == "__main__":
    sys.exit(main())
