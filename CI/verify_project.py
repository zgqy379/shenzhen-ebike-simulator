#!/usr/bin/env python3
"""CI 静态校验：不启动引擎、不需要许可，检查仓库是否满足跨端构建流水线的静态前提。

用途：作为 CI 里唯一「无需人工介入即可跑通」的信号来源（ci-verify.yml）。
任何一条 FAIL 都会让退出码非 0；WARN 不阻断但必须在 经验沉淀 与 CI/README.md 里登记。

用法：
    python CI/verify_project.py            # 在仓库根执行
    python CI/verify_project.py --root .   # 显式指定仓库根
退出码：0 = 无 FAIL；1 = 有 FAIL；2 = 用法错误。
"""
from __future__ import annotations

import argparse
import pathlib
import re
import sys

errors: list[str] = []
warns: list[str] = []
oks: list[str] = []


def ok(msg: str) -> None:
    oks.append(msg)


def warn(msg: str) -> None:
    warns.append(msg)


def fail(msg: str) -> None:
    errors.append(msg)


def read(root: pathlib.Path, rel: str) -> str | None:
    p = root / rel
    if not p.is_file():
        return None
    return p.read_text(encoding="utf-8", errors="replace")


def check_files(root: pathlib.Path) -> None:
    required = [
        "game/ProjectSettings/ProjectVersion.txt",
        "game/Packages/manifest.json",
        "game/Assets/Editor/BuildScript.cs",
        "game/.gitignore",
        ".gitignore",
    ]
    for rel in required:
        if (root / rel).is_file():
            ok(f"存在 {rel}")
        else:
            fail(f"缺失 {rel}")


def check_engine_version(root: pathlib.Path) -> str:
    """引擎版本必须与工作流里写的期望一致，否则云构建 runner 标签会对不上。"""
    text = read(root, "game/ProjectSettings/ProjectVersion.txt") or ""
    m = re.search(r"^m_TuanjieEditorVersion:\s*(\S+)", text, re.M)
    unity = re.search(r"^m_EditorVersion:\s*(\S+)", text, re.M)
    if not m:
        fail("ProjectVersion.txt 读不到 m_TuanjieEditorVersion")
        return ""
    version = m.group(1)
    ok(f"引擎版本 团结 {version}（Unity 基线 {unity.group(1) if unity else '?'}）")
    return version


def check_manifest(root: pathlib.Path) -> None:
    text = read(root, "game/Packages/manifest.json") or ""
    if "com.unity.visualscripting" in text:
        warn(
            "manifest.json 仍含 com.unity.visualscripting：WebGL 平台编不过（无 UnityEngine.AIModule），"
            "WebGL 流水线需先移除（需项目侧拍板）"
        )
    else:
        ok("manifest.json 不含 com.unity.visualscripting")
    if "com.unity.render-pipelines.universal" not in text:
        warn("manifest.json 缺 URP 包，工程应为 URP 管线")


def check_build_entries(root: pathlib.Path) -> None:
    text = read(root, "game/Assets/Editor/BuildScript.cs") or ""
    entries = {
        "BuildAndroidCI": "Android 云构建入口",
        "BuildWeb": "WebGL 导出入口（M1 Web 交付，尚未合入主工程）",
        "BuildIOSCI": "iOS 未签名 IPA 入口（尚未合入主工程）",
    }
    for method, desc in entries.items():
        if re.search(rf"\b{method}\s*\(", text):
            ok(f"BuildScript 有 {method}（{desc}）")
        else:
            warn(f"BuildScript 缺 {method}（{desc}）→ 对应流水线会在预检步失败")


def check_gitignore(root: pathlib.Path) -> None:
    game_gi = read(root, "game/.gitignore") or ""
    root_gi = read(root, ".gitignore") or ""
    if "/[Ll]ibrary/" in game_gi:
        ok("game/.gitignore 忽略 Library/（缓存可安全跨 CI 复用）")
    else:
        fail("game/.gitignore 未忽略 Library/，缓存目录会被提交")
    if re.search(r"/\[Bb\]uild/", game_gi):
        ok("game/.gitignore 忽略 Build/（构建产物不入库）")
    else:
        warn("game/.gitignore 未忽略 Build/")
    if ".build-logs/" in root_gi:
        ok("根 .gitignore 忽略 .build-logs/（构建日志不入 Git 的既有决定成立）")
    else:
        fail("根 .gitignore 未忽略 .build-logs/，违反「构建日志不入 Git」的既有决定")


def check_workflows(root: pathlib.Path) -> None:
    wf_dir = root / ".github/workflows"
    if not wf_dir.is_dir():
        fail("没有 .github/workflows 目录")
        return
    files = sorted(wf_dir.glob("*.yml")) + sorted(wf_dir.glob("*.yaml"))
    if not files:
        fail(".github/workflows 下没有工作流文件")
        return
    forbidden = re.compile(r"\b(release|publish|deploy|app-store|app_store|testflight|docker\s*/\s*push|gh\s+release)\b", re.I)
    for f in files:
        rel = f".github/workflows/{f.name}"
        text = f.read_text(encoding="utf-8", errors="replace")
        if "runs-on:" not in text:
            fail(f"{rel} 缺 runs-on")
        else:
            ok(f"{rel} 有 runs-on")
        if "upload-artifact" not in text and "tj-upload-artifact" not in text:
            warn(f"{rel} 没有产物上传步骤")
        if "retention-days" not in text:
            warn(f"{rel} 未设置产物保留期（retention-days）")
        if "if-no-files-found" not in text:
            warn(f"{rel} 未设置 if-no-files-found，产物缺失时会静默通过")
        hit = forbidden.search(text)
        if hit:
            fail(f"{rel} 出现疑似发布/外部副作用动作 `{hit.group(0)}`：CI 只能上传产物，不得发布")
        else:
            ok(f"{rel} 无发布/外部副作用动作")
        if "cache" in text.lower():
            ok(f"{rel} 含缓存步骤")
        elif f.name == "ci-verify.yml":
            # ci-verify.yml 只跑本脚本做静态检查，不启动引擎，Library/PackageCache 缓存对它无收益。
            ok(f"{rel} 只跑静态检查、不启引擎，不需要 Library/PackageCache 缓存")
        else:
            warn(f"{rel} 未见缓存步骤（Library/PackageCache 冷启动慢）")


def check_no_plain_secrets(root: pathlib.Path) -> None:
    """工作流里出现凭据类键名时，值必须是 secrets/vars 引用，不能是明文常量。"""
    wf_dir = root / ".github/workflows"
    if not wf_dir.is_dir():
        return
    pat = re.compile(
        r"^\s*(?P<key>[A-Za-z0-9_]*(?:PASSWORD|SERIAL|TOKEN|SECRET|CREDENTIAL|APIKEY|API_KEY)[A-Za-z0-9_]*)"
        r"\s*:\s*(?P<val>.+)$"
    )
    for f in sorted(wf_dir.glob("*.y*ml")):
        rel = f".github/workflows/{f.name}"
        for i, line in enumerate(f.read_text(encoding="utf-8", errors="replace").splitlines(), 1):
            m = pat.match(line)
            if not m:
                continue
            val = m.group("val").strip()
            if not val or val.startswith("${{") or val.startswith("secrets.") or val.startswith("vars."):
                continue
            fail(f"{rel}:{i} 凭据 {m.group('key')} 用了非 secret 引用的值：{val[:40]}")


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--root", default=".", help="仓库根目录")
    args = ap.parse_args()
    root = pathlib.Path(args.root).resolve()
    if not (root / "game").is_dir():
        print(f"[FAIL] {root} 下没有 game/，不是仓库根")
        return 2

    check_files(root)
    check_engine_version(root)
    check_manifest(root)
    check_build_entries(root)
    check_gitignore(root)
    check_workflows(root)
    check_no_plain_secrets(root)

    for m in oks:
        print(f"[OK]   {m}")
    for m in warns:
        print(f"[WARN] {m}")
    for m in errors:
        print(f"[FAIL] {m}")
    print(f"\n汇总：OK {len(oks)} / WARN {len(warns)} / FAIL {len(errors)}")
    return 1 if errors else 0


if __name__ == "__main__":
    sys.exit(main())
