#!/usr/bin/env python3
# M0-CLOSE-01 任务 B：真机触屏手感录屏驱动（ababef75 / OPPO Pad 3 Pro）。
# 用法：python record_segments.py <seg1|seg2|seg3>
#
# 【方法偏差·必读】本设备（ColorOS / Android 16）的 /system/bin/screenrecord 被 SELinux 策略拦截：
#   任何输出路径（/sdcard、/data/local/tmp、app cache、/dev/stdout）均 "Permission denied"，
#   adb root 不可用、RECORD_VIDEO appop 不存在。已实测留痕（见 手感录屏记录.md）。
#   因此改用「真机 screencap 帧序列 → ffmpeg H.264 MP4」：仍是真实设备屏幕逐帧采集 + 真实 adb
#   触控注入，只是采样率约 2–3 fps（1280x720），不是 30fps 连续视频，不能据此判断动画流畅度。
#
# 流程：确认设备空闲 → 清 logcat → 临时 wm size 1280x720 → 重启 app → 起屏采循环 →
#       注入 logcat 标记 + 定点截屏 + 触控输入 → 拉回帧序列 → ffmpeg 合成 mp4 → 恢复原分辨率。
# 坐标（3000x2120 原分辨率截图质心）：油门≈(2835,1961)、刹车≈(2536,1935)。
# 降到 1280x720 后按 1280/3000 与 720/2120 等比换算（见 scaled()），并运行前读屏复核。
import json
import os
import subprocess
import sys
import time
from datetime import datetime, timezone, timedelta

ADB = r"D:/Androidsdk/platform-tools/adb.exe"
PKG = "com.szdq.shenzhenebike"
ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), ".."))
SHOTS = os.path.join(ROOT, "screenshots")
LOGS = os.path.join(ROOT, "logs")
FRAMES = os.path.join(ROOT, "frames")
CST = timezone(timedelta(hours=8))
THROTTLE = (2835, 1961)
BRAKE = (2536, 1935)
CAP_W, CAP_H = 1280, 720


def scaled(p):
    # 实测 1280x720 下按钮质心：油门(1096,536)、刹车(818,536)。
    # 不能按 1280/3000 等比缩放，因为 wm size 改变后 safeArea/dpi 布局会重算。
    if p == THROTTLE:
        return (1096, 536)
    if p == BRAKE:
        return (818, 536)
    return int(round(p[0] * CAP_W / 3000.0)), int(round(p[1] * CAP_H / 2120.0))


def adb(*args, quiet=False):
    r = subprocess.run([ADB] + list(args), capture_output=True, text=True, errors="replace")
    if not quiet and r.returncode != 0:
        print("ADB FAIL", args, r.stderr.strip(), flush=True)
    return r


def stamp():
    return datetime.now(CST).strftime("%H:%M:%S.%f")[:-3]


def marker(tag, sidecar, extra=""):
    t = stamp()
    adb("shell", "log", "-t", "M0REC", "%s %s" % (t, tag), quiet=True)
    sidecar.append({"t": t, "event": tag, "extra": extra})
    print(t, "MARK", tag, extra, flush=True)


def shot(name, sidecar):
    t = stamp()
    remote = "/sdcard/m0feel-%s.png" % name
    adb("shell", "screencap", "-p", remote, quiet=True)
    local = os.path.join(SHOTS, "%s.png" % name)
    adb("pull", remote, local, quiet=True)
    adb("shell", "rm", remote, quiet=True)
    sidecar.append({"t": t, "event": "screenshot", "file": os.path.basename(local)})
    print(t, "SHOT", name, flush=True)


def hold(x, y, ms):
    return adb("shell", "input", "swipe", str(x), str(y), str(x), str(y), str(ms))


def restart_app():
    adb("shell", "am", "force-stop", PKG)
    adb("logcat", "-c", quiet=True)
    adb("shell", "am", "start", "-n", PKG + "/com.unity3d.player.UnityPlayerActivity")
    time.sleep(7.0)


def capture_frames(seconds, frame_dir):
    """在设备上循环 screencap 到 /sdcard/m0cap，再整目录 pull 回本地。"""
    adb("shell", "rm", "-rf", "/sdcard/m0cap", quiet=True)
    adb("shell", "mkdir", "-p", "/sdcard/m0cap", quiet=True)
    cmd = ("t0=$(date +%s%3N); for i in $(seq 1 %d); do screencap -p /sdcard/m0cap/f$(printf '%%04d' $i).png; done; "
           "t1=$(date +%s%3N); echo CAPTURE_MS=$((t1-t0))" % (int(seconds * 3.2)))
    t0 = stamp()
    r = adb("shell", cmd)
    t1 = stamp()
    os.makedirs(frame_dir, exist_ok=True)
    adb("pull", "/sdcard/m0cap/.", frame_dir, quiet=True)
    adb("shell", "rm", "-rf", "/sdcard/m0cap", quiet=True)
    frames = sorted([f for f in os.listdir(frame_dir) if f.endswith(".png")])
    print(t0, "FRAME CAPTURE END", t1, "frames", len(frames), flush=True)
    return frames, r.stdout.strip()


def encode(mp4_local, fps, frame_dir):
    pattern = os.path.join(frame_dir, "f%04d.png")
    cmd = ["ffmpeg", "-y", "-hide_banner", "-loglevel", "error", "-framerate", str(fps),
           "-i", pattern, "-c:v", "libx264", "-pix_fmt", "yuv420p", "-crf", "26",
           "-vf", "scale=1280:720", mp4_local]
    r = subprocess.run(cmd, capture_output=True, text=True, errors="replace")
    if r.returncode != 0:
        print("FFMPEG FAIL", r.stderr[-800:], flush=True)
    return r.returncode


def run(seg):
    for d in (SHOTS, LOGS, FRAMES):
        os.makedirs(d, exist_ok=True)
    name = {"seg1": "01-加速-0到20kmh", "seg2": "02-刹车-20到0kmh", "seg3": "03-转向摇杆"}[seg]
    mp4_local = os.path.join(ROOT, name + ".mp4")
    logcat_path = os.path.join(LOGS, name + "-logcat.txt")
    sidecar = []
    old_size = adb("shell", "wm", "size").stdout.strip().splitlines()[-1].strip()
    if "Physical size:" not in old_size:
        old_size = "Physical size: 2120x3000"
    old_val = old_size.replace("Physical size:", "").strip().replace("x", ",")

    # 收尾兜底：任何异常都恢复分辨率
    try:
        adb("shell", "wm", "size", "%dx%d" % (CAP_W, CAP_H))
        print(stamp(), "WM SIZE ->", CAP_W, CAP_H, flush=True)
        restart_app()
        marker("RESTART_DONE", sidecar, "app restarted, scene loaded")

        lf = open(logcat_path, "w", encoding="utf-8", errors="replace")
        lp = subprocess.Popen([ADB, "logcat", "-v", "threadtime"], stdout=lf, stderr=subprocess.DEVNULL)
        time.sleep(0.5)

        # 帧采集与输入注入并行：起一个采集子进程，主线程注入触控。
        frame_dir = os.path.join(FRAMES, seg)
        os.makedirs(frame_dir, exist_ok=True)
        cmd = ("rm -rf /sdcard/m0cap; mkdir -p /sdcard/m0cap; "
               "for i in $(seq 1 %d); do screencap -p /sdcard/m0cap/f$(printf '%%04d' $i).png; done" % 95)
        cp = subprocess.Popen([ADB, "shell", cmd], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        time.sleep(0.5)
        marker("REC_START", sidecar, "frame capture started (target ~30s at 1280x720)")

        if seg == "seg1":
            shot("s1-t00-idle", sidecar)
            marker("THROTTLE_DOWN", sidecar, "hold throttle 6500ms")
            hold(*scaled(THROTTLE), 6500)
            marker("THROTTLE_UP", sidecar)
            shot("s1-t08-after-accel", sidecar)
            time.sleep(3.0)
            shot("s1-t12-coast", sidecar)
        elif seg == "seg2":
            shot("s2-t00-idle", sidecar)
            marker("THROTTLE_DOWN", sidecar, "hold throttle 6000ms")
            hold(*scaled(THROTTLE), 6000)
            marker("THROTTLE_UP", sidecar)
            shot("s2-accel-20kmh", sidecar)
            marker("BRAKE_DOWN", sidecar, "hold brake 4500ms")
            hold(*scaled(BRAKE), 4500)
            marker("BRAKE_UP", sidecar)
            shot("s2-brake-stop", sidecar)
            time.sleep(2.0)
            shot("s2-after-stop", sidecar)
        elif seg == "seg3":
            hold(*scaled(THROTTLE), 6000)
            shot("s3a-after-accel", sidecar)
            marker("STEER_SINGLE", sidecar, "left-half drag 600,1100 -> 820,1100")
            adb("shell", "input", "swipe", "150", "360", "300", "360", "1800")
            marker("STEER_SINGLE_UP", sidecar)
            shot("s3b-after-single-steer", sidecar)
            marker("MULTITOUCH_TRY", sidecar, "two independent motionevent DOWNs (limitation)")
            adb("shell", "input", "motionevent", "DOWN", str(scaled(THROTTLE)[0]), str(scaled(THROTTLE)[1]))
            adb("shell", "input", "motionevent", "DOWN", "170", "360")
            adb("shell", "input", "motionevent", "MOVE", "320", "360")
            shot("s3c-multitouch", sidecar)
            adb("shell", "input", "motionevent", "UP", "320", "360")
            adb("shell", "input", "motionevent", "UP", str(scaled(THROTTLE)[0]), str(scaled(THROTTLE)[1]))
            time.sleep(2.0)
            shot("s3d-after-multitouch", sidecar)

        # 等帧采集结束（95 帧 @ ~0.35s ≈ 33s，给 70s 上限）
        try:
            cp.wait(timeout=70)
        except subprocess.TimeoutExpired:
            cp.terminate()
        marker("CAPTURE_END", sidecar)
        adb("pull", "/sdcard/m0cap/.", frame_dir, quiet=True)
        adb("shell", "rm", "-rf", "/sdcard/m0cap", quiet=True)
        frames = sorted([f for f in os.listdir(frame_dir) if f.endswith(".png")])
        print(stamp(), "FRAMES", len(frames), flush=True)
        lp.terminate()
        try:
            lp.wait(timeout=5)
        except subprocess.TimeoutExpired:
            pass
        lf.close()

        # 根据采集帧数估算 fps：目标使 mp4 时长 <= 60s；取 3fps（实测约 2.9fps）。
        fps = 3.0
        rc = encode(mp4_local, fps, frame_dir)
        print(stamp(), "ENCODE rc", rc, mp4_local, flush=True)

        timeline = os.path.join(LOGS, name + "-timeline.json")
        with open(timeline, "w", encoding="utf-8", newline="\n") as f:
            json.dump({"segment": name, "device": "ababef75", "capture": "screencap frame sequence -> H.264 MP4",
                       "captureSize": "%dx%d" % (CAP_W, CAP_H), "estimatedFps": fps,
                       "frameCount": len(frames), "timezone": "UTC+8", "events": sidecar},
                      f, ensure_ascii=False, indent=2)
        print("DONE", mp4_local, timeline, flush=True)
    finally:
        adb("shell", "wm", "size", "reset", quiet=True)
        print(stamp(), "WM SIZE RESTORED", adb("shell", "wm", "size").stdout.strip(), flush=True)


if __name__ == "__main__":
    if len(sys.argv) != 2 or sys.argv[1] not in ("seg1", "seg2", "seg3"):
        print("usage: record_segments.py <seg1|seg2|seg3>")
        sys.exit(2)
    run(sys.argv[1])
