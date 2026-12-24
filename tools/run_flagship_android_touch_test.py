#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""旗舰（或指定序列号）安卓真机一键触控/3D 门禁测试包装器。

特点：
- 不修改、不绕过 tools/verify_android_touch_telemetry.py 的任何判据；仅以 --serial 指定真机并调用官方脚本。
- 默认让官方脚本自行安装指定 APK（不传 --skip-install），测试生产默认设置（不注入任何 SZDQ_* 开关或 LUT flag）。
- 自动识别 ADB 在线设备：排除 emulator-* 模拟器；若有多台非模拟器设备且未给 --serial，拒绝盲跑以免误操作。
- 如实提示：旗舰机结果只能作为补充证据，不能替代需求基线所要求的中端安卓真机；原始 logcat 只落 raw/（.gitignore 忽略）。
"""
from __future__ import annotations

import argparse
import json
import os
import pathlib
import shutil
import subprocess
import sys
import time

REPO = pathlib.Path(__file__).resolve().parents[1]
OFFICIAL_GATE = REPO / "tools" / "verify_android_touch_telemetry.py"
DEFAULT_ADB = r"D:\Androidsdk\platform-tools\adb.exe"
DEFAULT_APK = pathlib.Path(r"C:\szdq-build\game-60fix\Build\AndroidMultiArch\ShenzhenEbikeSim-arm64-x86_64.apk")


def find_adb(explicit: str | None) -> str:
    if explicit:
        return explicit
    if pathlib.Path(DEFAULT_ADB).is_file():
        return DEFAULT_ADB
    on_path = shutil.which("adb")
    if on_path:
        return on_path
    raise SystemExit("未找到 adb，请用 --adb 指定 platform-tools/adb.exe 路径")


def list_devices(adb: str) -> list[tuple[str, str]]:
    p = subprocess.run([adb, "devices"], capture_output=True, text=True, timeout=30)
    out = []
    for ln in (p.stdout or "").splitlines()[1:]:
        parts = ln.strip().split()
        if len(parts) >= 2:
            out.append((parts[0], parts[1]))
    return out


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--serial", default=None, help="指定真机 ADB 序列号（多台非模拟器设备时必须指定）")
    ap.add_argument("--apk", default=str(DEFAULT_APK), help="待测 APK 路径（默认 r7 构建镜像产物）")
    ap.add_argument("--out", default=None, help="输出证据目录（默认新建 验收/Android/真机触控门禁-<时间戳>，拒绝覆盖）")
    ap.add_argument("--adb", default=None, help="adb.exe 路径")
    ap.add_argument("--skip-install", action="store_true", help="仅在已确认手机装有同一 SHA APK 时使用")
    args = ap.parse_args()

    adb = find_adb(args.adb)
    apk = pathlib.Path(args.apk)
    if not apk.is_file():
        raise SystemExit("APK 不存在：%s" % apk)
    if not OFFICIAL_GATE.is_file():
        raise SystemExit("官方门禁脚本不存在：%s" % OFFICIAL_GATE)

    devs = list_devices(adb)
    physical_online = [s for s, st in devs if st == "device" and not s.startswith("emulator-")]
    serial = args.serial
    if not serial:
        if len(physical_online) == 1:
            serial = physical_online[0]
        else:
            print("当前 ADB 设备列表：%s" % devs, file=sys.stderr)
            print("请插上真机并用 --serial <序列号> 指定要测的安卓真机（绝不自动对模拟器或不确定设备跑）。", file=sys.stderr)
            return 2

    out_dir = pathlib.Path(args.out) if args.out else (
        REPO / "验收" / "Android" / ("真机触控门禁-" + serial.replace(":", "_") + "-" + time.strftime("%Y%m%d-%H%M%S"))
    )
    if out_dir.exists() and any(out_dir.iterdir()):
        raise SystemExit("拒绝覆盖非空目录：%s" % out_dir)
    out_dir.mkdir(parents=True, exist_ok=True)

    env = {k: v for k, v in os.environ.items() if not k.upper().startswith("SZDQ_")}
    env["PYTHONIOENCODING"] = "utf-8"
    env["PATH"] = str(pathlib.Path(adb).parent) + os.pathsep + env.get("PATH", "")

    cmd = [sys.executable, "-u", "-X", "utf8", str(OFFICIAL_GATE), "--serial", serial, "--apk", str(apk), "--out", str(out_dir), "--adb", adb]
    if args.skip_install:
        cmd.append("--skip-install")

    print("[FLAGSHIP-GATE] serial=%s apk=%s" % (serial, apk))
    print("[FLAGSHIP-GATE] 注意：若该设备为旗舰机，本结果不能替代需求要求的中端安卓真机验收，仅作补充证据。")
    rc = subprocess.run(cmd, cwd=str(REPO), env=env).returncode

    rep_p = out_dir / "android-touch-telemetry-report.json"
    summary = {"exitCode": rc, "outDir": str(out_dir), "serial": serial, "apk": str(apk), "deviceScopeNote": "旗舰/指定真机补充验证；不替代中端机与鸿蒙真机未测项"}
    if rep_p.is_file():
        rep = json.loads(rep_p.read_text(encoding="utf-8", errors="replace"))
        summary.update({
            "pass": rep.get("pass"),
            "touchLoopPass": rep.get("touchLoopPass"),
            "render3dPass": rep.get("render3dPass"),
            "maxSpeedKmhDuringHold": rep.get("maxSpeedKmhDuringHold"),
            "distGainMDuringHold": rep.get("distGainMDuringHold"),
            "failedChecks": [k for k, v in (rep.get("checks") or {}).items() if not v],
        })
    (out_dir / "wrapper-summary.json").write_text(json.dumps(summary, ensure_ascii=False, indent=2) + "\n", encoding="utf-8", newline="\n")
    print("[FLAGSHIP-GATE] 结果：" + json.dumps(summary, ensure_ascii=False))
    return rc


if __name__ == "__main__":
    sys.exit(main())
