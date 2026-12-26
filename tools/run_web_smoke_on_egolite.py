#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""在 egolite 原生运行时内执行官方未修改的 Web 冒烟/城市/长局探针脚本（本机浏览器规则只用 egolite）。

实现：
1) 把 tag/lite/scripts 写入配置 JSON（ego 常驻服务进程不继承 CLI 的临时 env，读文件最稳）；
2) 调用 `ego-browser nodejs -e ...` 在 egolite 自带 Node 运行时内加载并执行 tools/egolite-pw-runner.mjs，
   由该 runner 将官方脚本里的 `require('playwright-core')` 映射到 egolite `task.newPage()` 页面与 `page.events()` CDP 事件流；
   全程不启动任何 Playwright/Chromium 进程，也不使用裸 `ego.exe` 手动 `--remote-debugging-port`（那会缺服务参数导致 Target crashed）；
3) 从 `验收/M0/egolite-official-<tag>/egolite-runner-summary.json` 读取真实结果。

注意：ego 是非 headless 活窗口，rAF 时间戳在主线程繁忙时可能慢于墙钟（游戏 loop dt 上限 0.05s），按固定墙钟 sleep 的个别物理项可能欠时；
      CI 的权威判据仍是 GitHub Actions headless Chromium（SZDQ_SMOKE_LITE=1）跑未改脚本。证据目录独立新建，不覆盖历史。
"""
import argparse
import json
import subprocess
import sys
import time
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--lite", type=int, default=1)
    ap.add_argument("--tag", default="")
    ap.add_argument("--scripts", nargs="*", default=["play-smoke.cjs", "city-smoke.cjs", "continuous-probe.cjs"])
    ap.add_argument("--timeout-sec", type=int, default=1800)
    a = ap.parse_args()

    tag = a.tag or ("run-" + str(int(time.time())))
    cfg_path = Path(r"C:\szdq-build") / f"egolite-pw-config-{tag}.json"
    # runner 默认读 C:/szdq-build/egolite-pw-config.json，先写专用文件再原子替换默认文件引用以兼容并发保护
    cfg = {"tag": tag, "lite": bool(a.lite), "scripts": a.scripts}
    cfg_bytes = (json.dumps(cfg, ensure_ascii=False, indent=2) + "\n").encode("utf-8")
    cfg_default = Path(r"C:\szdq-build\egolite-pw-config.json")
    cfg_default.write_bytes(cfg_bytes)
    cfg_path.write_bytes(cfg_bytes)

    runner_js = str(ROOT / "tools" / "egolite-pw-runner.mjs").replace("\\", "/")
    expr = (
        'const fs=await import("node:fs/promises");'
        f'const body=await fs.readFile("{runner_js}","utf8");'
        'await (new Function("return (async () => {\\n" + body + "\\n})()"))();'
    )
    t0 = time.time()
    p = subprocess.Popen(["ego-browser", "nodejs", "-e", expr], cwd=str(ROOT), stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    try:
        raw, _ = p.communicate(timeout=a.timeout_sec)
        rc = p.returncode
    except subprocess.TimeoutExpired:
        p.kill()
        raw, _ = p.communicate()
        rc = -999

    log_out = Path(r"C:\szdq-build") / f"egolite-official-runner-{tag}.log"
    log_out.write_bytes(raw)
    summary_path = ROOT / "验收" / "M0" / f"egolite-official-{tag}" / "egolite-runner-summary.json"
    summary = json.loads(summary_path.read_text(encoding="utf-8")) if summary_path.exists() else {"error": "summary json not found", "rc": rc}
    summary["wrapperRc"] = rc
    summary["wallSec"] = round(time.time() - t0, 1)
    summary["logFile"] = str(log_out)
    print(json.dumps(summary, ensure_ascii=False, indent=2)[:3000])
    ok = summary.get("allPass") is True
    return 0 if ok else 1


if __name__ == "__main__":
    raise SystemExit(main())
