#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""把 Web 成品线音频资产（48 项 Ogg Opus）同步为 Windows/团结引擎可导入的 Ogg Vorbis。

背景：web/play/audio/*.ogg 是 Ogg Opus（libopus VBR），团结引擎 2022.3 的 AudioClip 导入器只认
Ogg Vorbis / WAV / MP3 等，Opus 不保证能导入。因此用 ffmpeg(libvorbis) 原样转码（同文件名、同采样率、
同声道数、时长不变、不改响度——只做有损编码器切换），并原样复制 manifest.json 作为
game/Assets/Config/Audio/play_audio_manifest.json（随 ConfigBundle 进包，AudioDirector 运行时读）。

用法（仓库根）：
    python tools/export_win_audio.py            # 转码 48 项 + 复制清单 + 校验时长
    python tools/export_win_audio.py --check    # 只校验（不重写文件）
"""
import json
import shutil
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
WEB_AUDIO = ROOT / "web" / "play" / "audio"
WEB_MANIFEST = WEB_AUDIO / "manifest.json"
OUT_DIR = ROOT / "game" / "Assets" / "Resources" / "Audio" / "Play"
OUT_MANIFEST = ROOT / "game" / "Assets" / "Config" / "Audio" / "play_audio_manifest.json"

# 每层计数（与 manifest.summary.by_layer 对齐，脚本硬校验）
EXPECTED_LAYERS = {"music": 4, "ambience": 11, "event": 23, "ui": 4, "vehicle": 6}
DURATION_TOLERANCE_S = 0.08
VORBIS_QUALITY = "4"


def ffprobe_duration(path: Path) -> float:
    out = subprocess.check_output(
        ["ffprobe", "-v", "error", "-show_entries", "format=duration", "-of", "default=nw=1:nk=1", str(path)],
        text=True,
    ).strip()
    return float(out)


def main(argv):
    check_only = "--check" in argv
    manifest = json.loads(WEB_MANIFEST.read_text(encoding="utf-8"))
    files = manifest["files"]
    layers = {}
    for meta in files.values():
        layers[meta["layer"]] = layers.get(meta["layer"], 0) + 1
    if len(files) != 48:
        raise SystemExit("manifest 条目数不是 48：%d" % len(files))
    if layers != EXPECTED_LAYERS:
        raise SystemExit("分层计数与预期不符：%s" % layers)

    if not check_only:
        OUT_DIR.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(WEB_MANIFEST, OUT_MANIFEST)
        print("[win-audio] manifest 复制 → %s" % OUT_MANIFEST.relative_to(ROOT))

    missing, bad_dur, converted = [], [], 0
    total_bytes = 0
    for key, meta in files.items():
        src = WEB_AUDIO / meta["file"]
        dst = OUT_DIR / meta["file"]
        if not src.exists():
            missing.append("web:" + meta["file"])
            continue
        if not check_only:
            cmd = [
                "ffmpeg", "-y", "-loglevel", "error", "-i", str(src),
                "-map_metadata", "-1",
                "-c:a", "libvorbis", "-q:a", VORBIS_QUALITY,
                "-ar", str(meta.get("sample_rate", 48000)),
                "-ac", str(meta.get("channels", 2)),
                str(dst),
            ]
            subprocess.check_call(cmd)
            converted += 1
        if not dst.exists():
            missing.append("win:" + meta["file"])
            continue
        total_bytes += dst.stat().st_size
        dur = ffprobe_duration(dst)
        exp = float(meta["duration_s"])
        if abs(dur - exp) > DURATION_TOLERANCE_S and abs(dur - exp) / max(exp, 0.01) > 0.01:
            bad_dur.append((meta["file"], exp, round(dur, 3)))

    if not check_only:
        master = ROOT / "tools" / "audio" / "master_win_audio.py"
        if not master.exists():
            raise SystemExit("缺少 P5.1 舒适化母带脚本：" + str(master))
        subprocess.check_call([sys.executable, str(master)])

    out_manifest = json.loads(OUT_MANIFEST.read_text(encoding="utf-8"))
    same = out_manifest == manifest
    print("[win-audio] entries=%d layers=%s converted=%d missing=%d bad_dur=%d total_mb=%.2f manifest_equal=%s"
          % (len(files), layers, converted, len(missing), len(bad_dur), total_bytes / 1048576.0, same))
    if missing:
        print("  missing:", missing[:8])
    if bad_dur:
        print("  bad_dur:", bad_dur[:8])
    if missing or bad_dur or not same:
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))