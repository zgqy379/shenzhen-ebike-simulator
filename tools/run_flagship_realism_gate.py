#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""旗舰/真机 USB 实机门禁（绑定指定 APK SHA256，默认拒绝模拟器，兼容官方触控判据）。

用法：
  python tools/run_flagship_realism_gate.py --apk <apk路径> --expect-sha256 <64hex> --out <新证据目录> [--allow-emulator] [--self-test]

设计原则：
- 只走 USB ADB（不依赖任何账号 token），核对 APK 文件 SHA256 后才继续；
- 默认只允许物理真机（序列号不以 emulator- 开头，且 ro.kernel.qemu != 1），防止误把模拟器当旗舰真机；
- 串行执行：① 仓库原有未改 tools/verify_android_touch_telemetry.py（12 项门禁）；② 包内 RealismCommuteProbe 拉取并跑 verify_commute_realism_gates.py（若 APK 未内嵌探针则如实记 skipped，不伪造通过）；
- 证据写入全新目录（非空则拒绝覆盖），失败与首跑原样保留。
"""
import argparse
import hashlib
import json
import subprocess
import sys
import time
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
PKG = "com.szdq.shenzhenebike"
ACT = PKG + "/com.unity3d.player.UnityPlayerActivity"


def sha256(p: Path) -> str:
    h = hashlib.sha256()
    with p.open("rb") as f:
        for chunk in iter(lambda: f.read(1024 * 1024), b""):
            h.update(chunk)
    return h.hexdigest()


def find_adb() -> str:
    for c in (r"D:\Androidsdk\platform-tools\adb.exe", str(Path.home() / "AppData/Local/Android/Sdk/platform-tools/adb.exe")):
        if Path(c).exists():
            return c
    return "adb"


def adb(adb_bin: str, serial: str, args, timeout=60):
    r = subprocess.run([adb_bin, "-s", serial] + list(args), capture_output=True, timeout=timeout)
    return r.returncode, r.stdout, (r.stdout + r.stderr).decode("utf-8", "replace")


def list_devices(adb_bin: str):
    r = subprocess.run([adb_bin, "devices", "-l"], capture_output=True, timeout=20)
    devs = []
    for line in r.stdout.decode("utf-8", "replace").splitlines()[1:]:
        parts = line.strip().split()
        if len(parts) >= 2 and parts[1] == "device":
            devs.append(parts[0])
    return devs


def is_emulator(adb_bin: str, serial: str) -> bool:
    if serial.startswith("emulator-"):
        return True
    rc, out, _ = adb(adb_bin, serial, ["shell", "getprop", "ro.kernel.qemu"])
    return rc == 0 and out.decode("utf-8", "replace").strip() == "1"


def self_test() -> int:
    checks = [
        ("pkgFormatOk", PKG.count(".") >= 1 and ACT.startswith(PKG)),
        ("shaLen", len(sha256(Path(__file__))) == 64),
        ("emulatorSerialRejectedByDefault", is_serial_rejected("emulator-5554", False) and not is_serial_rejected("R5CT123456A", False)),
    ]
    ok = all(v for _, v in checks)
    print(json.dumps({"selfTestPass": ok, "checks": checks}, ensure_ascii=False))
    return 0 if ok else 1


def is_serial_rejected(serial: str, allow_emu: bool) -> bool:
    return (serial.startswith("emulator-")) and (not allow_emu)


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--apk", default="")
    ap.add_argument("--expect-sha256", default="")
    ap.add_argument("--out", default="")
    ap.add_argument("--serial", default="")
    ap.add_argument("--adb", default=find_adb())
    ap.add_argument("--allow-emulator", action="store_true")
    ap.add_argument("--skip-inapp-probe", action="store_true")
    ap.add_argument("--self-test", action="store_true")
    a = ap.parse_args()

    if a.self_test:
        return self_test()

    apk = Path(a.apk).resolve()
    if a.out:
        out = Path(a.out).resolve()
    else:
        stamp = time.strftime("%Y%m%d-%H%M%S")
        out = (ROOT / "验收" / "Android" / f"真机旗舰-gate-{stamp}").resolve()
    assert apk.is_file(), f"APK not found: {apk}"
    if out.exists() and any(out.iterdir()):
        raise SystemExit(f"refuse non-empty evidence dir: {out}")
    out.mkdir(parents=True, exist_ok=True)

    summary = {"startedAt": time.strftime("%Y-%m-%dT%H:%M:%S"), "apk": str(apk), "steps": {}, "pass": False}
    actual_sha = sha256(apk)
    summary["apkSha256"] = actual_sha
    if a.expect_sha256 and actual_sha.lower() != a.expect_sha256.lower():
        summary["error"] = f"APK SHA mismatch: actual={actual_sha} expect={a.expect_sha256.lower()}"
        (out / "flagship-gate-summary.json").write_text(json.dumps(summary, ensure_ascii=False, indent=2) + "\n", encoding="utf-8", newline="\n")
        print(json.dumps(summary, ensure_ascii=False, indent=2))
        return 2

    serial = a.serial
    if not serial:
        devs = list_devices(a.adb)
        non_emu = [d for d in devs if not is_serial_rejected(d, False) and not is_emulator(a.adb, d)]
        pool = non_emu if (non_emu and not a.allow_emulator) else devs
        if len(pool) != 1:
            summary["error"] = f"expected exactly 1 candidate device, got devices={devs} candidates={pool}; pass --serial"
            (out / "flagship-gate-summary.json").write_text(json.dumps(summary, ensure_ascii=False, indent=2) + "\n", encoding="utf-8", newline="\n")
            print(json.dumps(summary, ensure_ascii=False, indent=2))
            return 2
        serial = pool[0]
    if is_serial_rejected(serial, a.allow_emulator) or (not a.allow_emulator and is_emulator(a.adb, serial)):
        summary["error"] = f"refuse emulator for flagship gate (serial={serial}); pass --allow-emulator explicitly for emulator runs"
        (out / "flagship-gate-summary.json").write_text(json.dumps(summary, ensure_ascii=False, indent=2) + "\n", encoding="utf-8", newline="\n")
        print(json.dumps(summary, ensure_ascii=False, indent=2))
        return 2
    summary["serial"] = serial

    # 屏幕常亮与唤醒解锁（物理真机仍需用户事先开启 USB 调试并点亮屏幕）
    adb(a.adb, serial, ["shell", "settings", "put", "global", "stay_on_while_plugged_in", "3"])
    adb(a.adb, serial, ["shell", "wm", "dismiss-keyguard"])

    # Step 1: official unmodified touch + 3D gate (uses its own fresh install / cleanboot flow)
    gate_out = out / "official-android-touch-gate"
    cmd = [sys.executable, "-u", str(ROOT / "tools" / "verify_android_touch_telemetry.py"),
           "--apk", str(apk), "--serial", serial, "--out", str(gate_out)]
    t0 = time.time()
    p = subprocess.Popen(cmd, cwd=str(ROOT), stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    try:
        raw, _ = p.communicate(timeout=900)
        rc1 = p.returncode
    except subprocess.TimeoutExpired:
        p.kill()
        raw, _ = p.communicate()
        rc1 = -999
    (out / "official-gate-stdout.txt").write_bytes(raw)
    gate_json = gate_out / "android-touch-telemetry-report.json"
    gate_rep = json.loads(gate_json.read_text(encoding="utf-8")) if gate_json.exists() else {}
    summary["steps"]["officialTouchGate"] = {
        "rc": rc1, "pass": gate_rep.get("pass"), "checks": gate_rep.get("checks"),
        "wallSec": round(time.time() - t0, 1), "report": str(gate_json),
    }

    # Step 2: in-APK RealismCommuteProbe (if bridge compiled into APK)
    if not a.skip_inapp_probe:
        ext_dir = f"/storage/emulated/0/Android/data/{PKG}/files/realism_flagship"
        adb(a.adb, serial, ["shell", "rm", "-rf", ext_dir])
        adb(a.adb, serial, ["shell", "am", "force-stop", PKG])
        adb(a.adb, serial, ["shell", "logcat", "-c"])
        unity_args = f"-city -realism-probe -m0-touch-on -realism-out={ext_dir}"
        am_shell = f"am start -n {ACT} --es unity '{unity_args}'"
        adb(a.adb, serial, ["shell", am_shell], timeout=30)
        t1 = time.time()
        found = False
        while time.time() - t1 < 240:
            rc, _, _ = adb(a.adb, serial, ["shell", "ls", ext_dir + "/realism-probe.json"], timeout=20)
            if rc == 0:
                time.sleep(3)
                found = True
                break
            time.sleep(4)
        probe_info = {"deviceJsonFound": found}
        if found:
            tmp = Path("C:/szdq-build") / f"flagship-pull-{int(time.time())}"
            adb(a.adb, serial, ["pull", ext_dir, str(tmp)], timeout=120)
            dst = out / "inapp-probe"
            import shutil
            if dst.exists():
                shutil.rmtree(dst)
            shutil.copytree(tmp, dst)
            js = list(dst.rglob("realism-probe.json"))
            if js:
                j = json.loads(js[0].read_text(encoding="utf-8"))
                probe_info["probePass"] = j.get("pass")
                probe_info["probePassed"] = j.get("passed")
                probe_info["probeTotal"] = j.get("total")
                probe_info["reportPath"] = str(js[0])
        summary["steps"]["inAppRealismProbe"] = probe_info

    t_ok = summary["steps"]["officialTouchGate"]["pass"] is True and summary["steps"]["officialTouchGate"]["rc"] == 0
    p_ok = True if a.skip_inapp_probe else (summary["steps"]["inAppRealismProbe"].get("probePass") is True)
    summary["pass"] = bool(t_ok and p_ok)
    summary["finishedAt"] = time.strftime("%Y-%m-%dT%H:%M:%S")
    (out / "flagship-gate-summary.json").write_text(json.dumps(summary, ensure_ascii=False, indent=2) + "\n", encoding="utf-8", newline="\n")
    print(json.dumps(summary, ensure_ascii=False, indent=2))
    return 0 if summary["pass"] else 1


if __name__ == "__main__":
    raise SystemExit(main())
