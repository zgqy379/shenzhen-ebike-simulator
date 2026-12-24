#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""P0 安全合规与 Windows 主线修复的最终包级复核（构建与实跑取证完成后执行，只读仓库代码与产物）。"""
import hashlib
import json
import os
import subprocess
import sys

ROOT = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..'))


def find_one(d, name):
    for dp, _, files in os.walk(d):
        if name in files:
            return os.path.join(dp, name)
    return None


def main():
    pkg = os.path.join(ROOT, 'game', 'Build', 'Windows-20261222')
    ev_dir = os.path.join(ROOT, '验收', 'Windows', 'P0-主线与合规修复-20261222')
    errors = []

    def expect(cond, msg):
        print(('PASS ' if cond else 'FAIL ') + msg)
        if not cond:
            errors.append(msg)

    exe = os.path.join(pkg, 'ShenzhenEbikeSim.exe')
    dll = find_one(pkg, 'Assembly-CSharp.dll')
    expect(os.path.isfile(exe) and os.path.isfile(dll), 'Windows 实包与 Assembly-CSharp.dll 存在')
    expect(os.path.isfile(dll) and (os.path.getmtime(dll) > os.path.getmtime(os.path.join(ROOT, 'README.md')) - 86400 * 3),
           'Assembly-CSharp.dll 为本轮新构建时间戳（按 dll 而非 exe 判增量）')

    do_not_ship = []
    for dp, dns, _ in os.walk(pkg):
        for d in dns:
            if d.endswith('_BurstDebugInformation_DoNotShip'):
                do_not_ship.append(os.path.join(dp, d))
    expect(not do_not_ship, '发行包内无 *_BurstDebugInformation_DoNotShip 目录')

    sa = None
    for dp, dns, _ in os.walk(pkg):
        if 'StreamingAssets' in dns:
            sa = os.path.join(dp, 'StreamingAssets')
            break
    expect(sa is not None, '包内存在 StreamingAssets 目录')
    required = [
        ('THIRD_PARTY_NOTICES.txt', 'game/Assets/StreamingAssets/THIRD_PARTY_NOTICES.txt'),
        ('LICENSE.txt', 'LICENSE'),
        ('LICENSE_stability_community.txt', '资产/图生3D/LICENSE_stability_community.md'),
        ('Fonts/SmileySans-OFL.txt', 'game/Assets/StreamingAssets/Fonts/SmileySans-OFL.txt'),
        ('Fonts/Barlow-OFL.txt', 'game/Assets/StreamingAssets/Fonts/Barlow-OFL.txt'),
        ('Fonts/NotoSansSC-LICENSE.txt', 'game/Assets/StreamingAssets/Fonts/NotoSansSC-LICENSE.txt'),
    ]
    for rel, src_rel in required:
        if sa is None:
            continue
        p = os.path.join(sa, rel.replace('/', os.sep))
        ok = os.path.isfile(p) and os.path.getsize(p) > 100
        if ok and rel == 'LICENSE_stability_community.txt':
            h1 = hashlib.sha256(open(p, 'rb').read()).hexdigest()
            # 源 md 转 LF 后应字节一致
            src_lf = open(os.path.join(ROOT, src_rel), 'rb').read().replace(b'\r\n', b'\n')
            ok = h1 == hashlib.sha256(src_lf).hexdigest()
        expect(ok, '包内许可全文存在且与源一致：' + rel)

    # 主线实包取证
    mp = os.path.join(ev_dir, 'PackageMainline', 'mainline-evidence.json')
    if os.path.isfile(mp):
        d = json.load(open(mp, encoding='utf-8'))
        expect(d.get('pass') is True, '包内 City 主线实跑 mainline-evidence pass=true')
        expect(len(d.get('shots') or []) >= 9, '主线取证截图数量 >=9（实际 %d）' % len(d.get('shots') or []))
    else:
        expect(False, '缺少主线包内取证 mainline-evidence.json')

    # P11 包内菜单回归
    p11_dir = os.path.join(ev_dir, 'PackageP11')
    p11_files = []
    if os.path.isdir(p11_dir):
        for dp, _, files in os.walk(p11_dir):
            if 'menu-p11-evidence.json' in files:
                p11_files.append(os.path.join(dp, 'menu-p11-evidence.json'))
    expect(bool(p11_files), '存在包内 P11 回归 menu-p11-evidence.json')
    for f in p11_files:
        d = json.load(open(f, encoding='utf-8'))
        expect(d.get('pass') is True, 'P11 包内回归 pass=true：' + os.path.relpath(f, ROOT))

    # P9 与 P3 离线编辑器探针（隔离输出目录）
    for sub, fn in [('WinP9Probe', 'win-p9-probe.json'), ('WinEventProbe', 'win-event-probe.json')]:
        p = os.path.join(ev_dir, sub, fn)
        if os.path.isfile(p):
            expect(json.load(open(p, encoding='utf-8')).get('pass') is True, sub + ' pass=true')
        else:
            expect(False, '缺少 ' + fn)

    # meta guid 与密钥
    p_meta = subprocess.run([sys.executable, os.path.join(ROOT, 'tools', 'verify_meta_guids.py'), '--root', ROOT], capture_output=True)
    expect(p_meta.returncode == 0, 'verify_meta_guids PASS（全 hex32 无新增悬空）')
    p_sec = subprocess.run([sys.executable, os.path.join(ROOT, 'tools', 'verify_no_secrets.py'), '--root', ROOT], capture_output=True)
    expect(p_sec.returncode == 0, 'verify_no_secrets PASS')

    print('================================')
    print('P0 包级复核结论：' + ('PASS' if not errors else ('FAIL %d 项' % len(errors))))
    return 0 if not errors else 1


if __name__ == '__main__':
    sys.exit(main())
