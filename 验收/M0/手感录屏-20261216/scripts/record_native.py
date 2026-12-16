#!/usr/bin/env python3
# M0-CLOSE-01 任务 B（最终版）：原生 3000x2120 真机帧序列录屏。
# 用法：python record_native.py <seg1|seg2|seg3>
# 为何不用 adb shell screenrecord：本设备 ColorOS/Android16 上该二进制被 SELinux 拦截，
#   所有输出路径均 Permission denied（已留痕）。故用真机 screencap 逐帧采集 → ffmpeg H.264。
# 为何不用 wm size 1280x720：该模式下 Unity safeArea 触控坐标与截图不一致，油门注入失效；
#   原生 3000x2120 下油门(2835,1961)/刹车(2536,1935) 已验证可用。
# 采样率约 1.4fps（原生 3000x2120 screencap 耗时约 0.7s），只作为操作/HUD 变化证据，
# 不能据此判断动画流畅度；验收标准 1.1 的 60s 上限按 mp4 时长控制。
import json
import os
import threading
import subprocess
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


def a(*args):
    return subprocess.run([ADB] + list(args), capture_output=True, text=True, errors="replace")


def stamp():
    return datetime.now(CST).strftime("%H:%M:%S.%f")[:-3]


def marker(tag, sidecar, extra=""):
    t = stamp()
    a("shell", "log", "-t", "M0REC", "%s %s" % (t, tag))
    sidecar.append({"t": t, "event": tag, "extra": extra})
    print(t, "MARK", tag, extra, flush=True)


def grab(name, sidecar):
    """直接 exec-out 抓一帧到本机（不经设备文件），稳定可靠。"""
    t = stamp()
    r = subprocess.run([ADB, "exec-out", "screencap", "-p"], capture_output=True)
    p = os.path.join(SHOTS, name + ".png")
    open(p, "wb").write(r.stdout)
    sidecar.append({"t": t, "event": "screenshot", "file": os.path.basename(p), "bytes": len(r.stdout)})
    print(t, "SHOT", name, len(r.stdout), flush=True)
    return p


def hold(x, y, ms):
    a("shell", "input", "swipe", str(x), str(y), str(x), str(y), str(ms))


def cap_loop(count, frame_dir, sidecar):
    """在 Python 线程里用 exec-out 逐帧抓到本机，避免设备文件路径与 pull 的不确定性。"""
    os.makedirs(frame_dir, exist_ok=True)
    marker("CAPTURE_START", sidecar, "frames=%d" % count)
    state = {"stop": False, "n": 0}

    def worker():
        for i in range(1, count + 1):
            if state["stop"]:
                break
            r = subprocess.run([ADB, "exec-out", "screencap", "-p"], capture_output=True)
            if r.stdout[:8] == b"\x89PNG\r\n\x1a\n":
                open(os.path.join(frame_dir, "f%04d.png" % i), "wb").write(r.stdout)
                state["n"] += 1
        print(stamp(), "CAPTURE WORKER DONE n=", state["n"], flush=True)

    th = threading.Thread(target=worker, daemon=True)
    th.start()
    return th, frame_dir, state


def finish_capture(th, frame_dir, sidecar, fps, state):
    th.join(timeout=180)
    state["stop"] = True
    marker("CAPTURE_END", sidecar)
    frames = sorted(f for f in os.listdir(frame_dir) if f.endswith(".png"))
    print(stamp(), "FRAMES", len(frames), flush=True)
    return frames


def encode(mp4_local, frame_dir, fps):
    pattern = os.path.join(frame_dir, "f%04d.png")
    cmd = ["ffmpeg", "-y", "-hide_banner", "-loglevel", "error", "-framerate", str(fps),
           "-i", pattern, "-c:v", "libx264", "-pix_fmt", "yuv420p", "-crf", "26",
           "-vf", "scale=1280:720", mp4_local]
    r = subprocess.run(cmd, capture_output=True, text=True, errors="replace")
    if r.returncode != 0:
        print("FFMPEG FAIL", r.stderr[-600:], flush=True)
    return r.returncode


def run(seg):
    for d in (SHOTS, LOGS, FRAMES):
        os.makedirs(d, exist_ok=True)
    name = {"seg1": "01-加速-0到20kmh", "seg2": "02-刹车-20到0kmh", "seg3": "03-转向摇杆"}[seg]
    mp4_local = os.path.join(ROOT, name + ".mp4")
    logcat_path = os.path.join(LOGS, name + "-logcat.txt")
    frame_dir = os.path.join(FRAMES, "native-" + seg)
    sidecar = []

    a("shell", "am", "force-stop", PKG)
    a("logcat", "-c")
    a("shell", "am", "start", "-n", PKG + "/com.unity3d.player.UnityPlayerActivity")
    time.sleep(8)
    marker("RESTART_DONE", sidecar, "native 3000x2120")

    lf = open(logcat_path, "w", encoding="utf-8", errors="replace")
    lp = subprocess.Popen([ADB, "logcat", "-v", "threadtime"], stdout=lf, stderr=subprocess.DEVNULL)
    time.sleep(0.5)

    # 原生分辨率约 0.7s/帧；45 帧约 32s，控制在 60s 上限内。
    th, frame_dir, cap_state = cap_loop(42, frame_dir, sidecar)
    time.sleep(1.0)

    if seg == "seg1":
        grab("n1-idle", sidecar)
        marker("THROTTLE_DOWN", sidecar, "hold 6500ms")
        hold(*THROTTLE, 6500)
        marker("THROTTLE_UP", sidecar)
        grab("n1-accel-24kmh", sidecar)
        time.sleep(2.5)
        grab("n1-coast", sidecar)
    elif seg == "seg2":
        grab("n2-idle", sidecar)
        marker("THROTTLE_DOWN", sidecar, "hold 6000ms")
        hold(*THROTTLE, 6000)
        marker("THROTTLE_UP", sidecar)
        grab("n2-accel", sidecar)
        marker("BRAKE_DOWN", sidecar, "hold 4500ms")
        hold(*BRAKE, 4500)
        marker("BRAKE_UP", sidecar)
        grab("n2-braked", sidecar)
        time.sleep(2.0)
        grab("n2-stopped", sidecar)
    elif seg == "seg3":
        hold(*THROTTLE, 6000)
        grab("n3-accel", sidecar)
        marker("STEER_SINGLE", sidecar, "left-half drag 600,1100 -> 850,1100")
        a("shell", "input", "swipe", "600", "1100", "850", "1100", "2000")
        grab("n3-after-single-steer", sidecar)
        marker("MULTITOUCH_TRY", sidecar, "independent DOWNs; likely not a real gesture")
        a("shell", "input", "motionevent", "DOWN", str(THROTTLE[0]), str(THROTTLE[1]))
        a("shell", "input", "motionevent", "DOWN", "650", "1100")
        a("shell", "input", "motionevent", "MOVE", "850", "1100")
        grab("n3-multitouch", sidecar)
        a("shell", "input", "motionevent", "UP", "850", "1100")
        a("shell", "input", "motionevent", "UP", str(THROTTLE[0]), str(THROTTLE[1]))
        time.sleep(2.0)
        grab("n3-final", sidecar)

    frames = finish_capture(th, frame_dir, sidecar, 1.4, cap_state)
    lp.terminate()
    try:
        lp.wait(timeout=5)
    except subprocess.TimeoutExpired:
        pass
    lf.close()

    fps = 1.4
    rc = encode(mp4_local, frame_dir, fps)
    print(stamp(), "ENCODE rc", rc, mp4_local, flush=True)
    timeline = os.path.join(LOGS, name + "-timeline.json")
    with open(timeline, "w", encoding="utf-8", newline="\n") as f:
        json.dump({"segment": name, "device": "ababef75", "method": "native screencap frames -> H.264 MP4",
                   "nativeSize": "3000x2120", "mp4Size": "1280x720", "fps": fps,
                   "frameCount": len(frames), "timezone": "UTC+8", "events": sidecar},
                  f, ensure_ascii=False, indent=2)
    print("DONE", mp4_local, timeline, flush=True)


if __name__ == "__main__":
    import sys
    if len(sys.argv) != 2 or sys.argv[1] not in ("seg1", "seg2", "seg3"):
        print("usage: record_native.py <seg1|seg2|seg3>")
        sys.exit(2)
    run(sys.argv[1])
