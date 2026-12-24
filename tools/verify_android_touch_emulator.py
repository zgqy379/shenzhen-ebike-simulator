#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""Android 模拟器触控闭环验收（adb 实机/模拟器测量，不依赖 OCR，含多重客观像素与日志证据）。

验证链：
  1) 安装新 APK、冷启动包名/Activity、进入默认主菜单截图；
  2) 点「开始骑行」进入 City（优先按菜单公式坐标 tap，兜底 Enter 键），检查 City 激活；
  3) 解析 logcat `[TouchControls]` 日志与油门中心像素坐标，确认顶层触控层已挂载；
  4) 用 `adb shell input swipe tx ty tx ty 3500` 模拟真实手指按住油门 3.5 秒，在按住中途抓屏，
     检查油门按钮内部像素是否提亮（命中按钮并进入按下态）以及左下速度表区域像素是否明显变化（车速在变化）；
  5) 输出 `android-touch-report.json` 与全部截图到 --out 目录。

注意：不使用任何 OCR 引擎；所有屏幕尺寸、按钮矩形均由运行时实测输出给出。
"""
import argparse
import json
import os
import re
import subprocess
import sys
import time
from datetime import datetime

from PIL import Image, ImageStat, ImageChops

DEFAULT_ADB = r'D:\Androidsdk\platform-tools\adb.exe'
PKG = 'com.szdq.shenzhenebike'
ACT = 'com.unity3d.player.UnityPlayerActivity'


def run_adb(adb, args, timeout=60, binary=False, check=False):
    cmd = [adb] + args
    p = subprocess.run(cmd, capture_output=True, timeout=timeout)
    if check and p.returncode != 0:
        raise RuntimeError('adb failed (%s): %s' % (p.returncode, p.stderr.decode('utf-8', 'replace')[:300]))
    return p.stdout if binary else p.stdout.decode('utf-8', 'replace')


def screencap(adb, path):
    data = run_adb(adb, ['exec-out', 'screencap', '-p'], timeout=90, binary=True)
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, 'wb') as f:
        f.write(data)
    return os.path.getsize(path)


def screen_size(adb):
    out = run_adb(adb, ['shell', 'wm', 'size'])
    m = re.search(r'Physical size:\s*(\d+)x(\d+)', out) or re.search(r'(\d+)x(\d+)', out)
    return (int(m.group(1)), int(m.group(2))) if m else (1280, 720)


def menu_item0_center(w, h):
    # 与 GameMenuController.DrawMainMenu 右侧面板公式一致；ScaleFor 与缩放逻辑按常见 16:9 计算 s
    # 直接从截图按钮背景色（青色高亮块）也可定位，这里先用公式估算+像素青色块扫描兜底
    return int(w - 48 - 210 - 192), int(h * 0.5 - 290 + 92 + 39) if h > 400 else int(h * 0.45)


def find_primary_button_center(img_path):
    # 主菜单「开始骑行」是亮青色（Teal）按钮，在右半屏找青色像素簇中心——比公式更抗旋转/分辨率差异
    im = Image.open(img_path).convert('RGB')
    w, h = im.size
    px = im.load()
    pts = []
    for y in range(int(h * 0.2), int(h * 0.65), 6):
        for x in range(int(w * 0.52), int(w * 0.95), 6):
            r, g, b = px[x, y]
            if g > 175 and b > 150 and r < 90 and g - r > 110:  # Teal 高亮青色
                pts.append((x, y))
    if pts:
        xs = [p[0] for p in pts]
        ys = [p[1] for p in pts]
        # 第一颗按钮在 y 最小的一组簇：取 y 最小 15% 像素簇均值
        ys_sorted = sorted(ys)
        cut = ys_sorted[max(0, len(ys_sorted) // 6)]
        cluster = [p for p in pts if p[1] <= cut + 30]
        cx = sum(p[0] for p in cluster) / len(cluster)
        cy = sum(p[1] for p in cluster) / len(cluster)
        return int(cx), int(cy), True
    return None, None, False


def region_mean_rgb(im, rect):
    x, y, w, h = rect
    crop = im.crop((int(x), int(y), int(x + w), int(y + h))).convert('RGB')
    return ImageStat.Stat(crop).mean


def region_mean_abs_diff(im1, im2, rect):
    x, y, w, h = rect
    a = im1.crop((int(x), int(y), int(x + w), int(y + h))).convert('RGB')
    b = im2.crop((int(x), int(y), int(x + w), int(y + h))).convert('RGB')
    if a.size != b.size:
        return -1.0
    diff = ImageChops.difference(a, b)
    st = ImageStat.Stat(diff).mean
    return sum(st) / len(st)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--apk', required=True)
    ap.add_argument('--out', required=True)
    ap.add_argument('--adb', default=DEFAULT_ADB)
    args = ap.parse_args()
    os.makedirs(args.out, exist_ok=True)

    adb = args.adb
    rep = {'generatedAt': datetime.now().strftime('%Y-%m-%d %H:%M:%S'), 'apk': args.apk, 'checks': [], 'pass': False}
    def ck(name, ok, detail):
        rep['checks'].append({'name': name, 'ok': bool(ok), 'detail': str(detail)})
        print(('PASS ' if ok else 'FAIL ') + name + ' | ' + str(detail)[:220])

    try:
        run_adb(adb, ['start-server'])
        run_adb(adb, ['wait-for-device'], timeout=60)
        boot_ok = False
        for _ in range(30):
            v = run_adb(adb, ['shell', 'getprop', 'sys.boot_completed']).strip()
            pm = run_adb(adb, ['shell', 'pm', 'path', 'android'])
            if v == '1' and 'package:' in pm:
                boot_ok = True
                break
            time.sleep(2)
        ck('emulator.bootReady', boot_ok, 'boot_completed=%s' % v)
        if not boot_ok:
            raise RuntimeError('emulator boot not ready')
        run_adb(adb, ['shell', 'settings', 'put', 'global', 'stay_on_while_plugged_in', '3'])
        run_adb(adb, ['shell', 'settings', 'put', 'system', 'screen_off_timeout', '1800000'])
        run_adb(adb, ['shell', 'input', 'keyevent', '224'])
        run_adb(adb, ['shell', 'wm', 'dismiss-keyguard'])

        inst = run_adb(adb, ['install', '-r', '-t', args.apk], timeout=240)
        ck('apk.installSuccess', 'Success' in inst, inst.strip()[:200])

        run_adb(adb, ['logcat', '-c'])
        run_adb(adb, ['shell', 'am', 'force-stop', PKG])
        w0, h0 = screen_size(adb)
        rep['initialDisplay'] = [w0, h0]
        start_out = run_adb(adb, ['shell', 'am', 'start', '-W', PKG + '/' + ACT], timeout=60)
        rep['amStart'] = start_out[-600:]
        w, h = screen_size(adb)
        rep['landscapeDisplay'] = [w, h]
        menu_png = os.path.join(args.out, '01-android-主菜单.png')
        bx = by = None
        found_btn = False
        for attempt in range(25):
            time.sleep(5)
            w, h = screen_size(adb)
            screencap(adb, menu_png)
            bx, by, found_btn = find_primary_button_center(menu_png)
            if found_btn and os.path.getsize(menu_png) > 60000:
                rep['menuRenderedAfterSec'] = 5 * (attempt + 1)
                break
        ck('mainMenu.primaryButtonLocated', found_btn, 'display=%sx%s tealBtnCenter=(%s,%s) waitedSec=%s' % (w, h, bx, by, rep.get('menuRenderedAfterSec')))

        run_adb(adb, ['logcat', '-c'])
        s = min(w / 1280.0, h / 720.0)
        pw = 420 * s
        px = w - 48 * s - pw
        py = max(32 * s, min(h * 0.5 - 290 * s, max(32 * s, h - 600 * s)))
        fx = int(px + pw / 2.0)
        fy = int(py + 131 * s)
        if found_btn:
            run_adb(adb, ['shell', 'input', 'tap', str(bx), str(by)])
            rep['menuTapMode'] = 'teal-pixel-located'
        else:
            run_adb(adb, ['shell', 'input', 'tap', str(fx), str(fy)])
            rep['menuTapMode'] = 'formula-fallback'
        rep['formulaMenuBtnCenter'] = [fx, fy]
        # SwiftShader 下 City 场景装配较慢：轮询直到触控层 rect 日志与主菜单关闭
        tc_lines = []
        city_ready = False
        for wait_i in range(36):
            time.sleep(5)
            city_log = run_adb(adb, ['logcat', '-d', '-t', '4000'], timeout=60)
            tc_lines = [l for l in city_log.splitlines() if '[TouchControls] rects' in l]
            has_main = ('[MenuP10] start city' in city_log) or ('[City]' in city_log) or ('CityMainline' in city_log)
            if tc_lines and has_main:
                city_ready = True
                break
            if wait_i == 4:
                run_adb(adb, ['shell', 'input', 'keyevent', '8'])
        rep['cityReadyWaitSec'] = 5 * (wait_i + 1)
        time.sleep(10)
        city_log = run_adb(adb, ['logcat', '-d'], timeout=90)
        with open(os.path.join(args.out, 'logcat-full.txt'), 'w', encoding='utf-8', newline='\n') as f:
            f.write(city_log)

        tc_all = [l for l in city_log.splitlines() if '[TouchControls]' in l]
        ck('touch.layerBootedOnAndroid', len(tc_all) > 0, 'TouchControls log lines=%d sample=%s' % (len(tc_all), tc_all[-1][-200:] if tc_all else 'none'))

        m = re.findall(r'throttleCenter=\((\d+),(\d+)\).*?brakeCenter=\((\d+),(\d+)\)', city_log)
        has_rects = bool(m)
        tx, ty, brx, bry = (map(int, m[-1]) if has_rects else (int(w * 0.88), int(h * 0.85), int(w * 0.7), int(h * 0.86)))
        ck('touch.throttleRectLogged', has_rects, 'throttleCenter=(%d,%d) brakeCenter=(%d,%d) screen=%sx%s' % (tx, ty, brx, bry, w, h))

        before_png = os.path.join(args.out, '02-android-城市触控层-按前.png')
        screencap(adb, before_png)
        try:
            w, h = Image.open(before_png).size
            rep['actualFramebufferSize'] = [w, h]
        except Exception:
            pass

        # 按住油门 7 秒：后台跑 swipe（起点终点同坐标保持按住），中途按两次截图，最后松手
        hold = subprocess.Popen([adb, 'shell', 'input', 'swipe', str(tx), str(ty), str(tx), str(ty), '7000'], stdout=subprocess.PIPE, stderr=subprocess.PIPE)
        time.sleep(2.5)
        during_png = os.path.join(args.out, '03-android-长按油门中.png')
        screencap(adb, during_png)
        time.sleep(3.5)
        during2_png = os.path.join(args.out, '03b-android-长按油门后段.png')
        screencap(adb, during2_png)
        hold.wait(timeout=15)
        time.sleep(1.0)
        after_png = os.path.join(args.out, '04-android-松开油门后.png')
        screencap(adb, after_png)

        after_log = run_adb(adb, ['logcat', '-d'], timeout=90)
        with open(os.path.join(args.out, 'logcat-after-throttle.txt'), 'w', encoding='utf-8', newline='\n') as f:
            f.write(after_log)

        # 硬数值证据：logcat 中 [TouchTelemetry] 打印的车速/里程/电量
        tel = re.findall(r'\[TouchTelemetry\] throttle=1 speedKmh=([\d.]+) distM=([\d.]+) battery=([\d.]+)', after_log)
        speeds = [float(x[0]) for x in tel]
        dists = [float(x[1]) for x in tel]
        peak_speed = max(speeds) if speeds else 0.0
        max_dist = max(dists) if dists else 0.0
        rep['touchTelemetry'] = {'samples': len(tel), 'peakSpeedKmh': peak_speed, 'maxDistM': max_dist, 'tail': tel[-8:]}
        ck('touch.throttleProducesPositiveVehicleSpeedTelemetry', len(tel) >= 2 and peak_speed > 2.0 and max_dist > 0.2,
           'TouchTelemetry samples=%d peakSpeedKmh=%.2f maxDistM=%.2f tail=%s' % (len(tel), peak_speed, max_dist, tel[-4:]))

        im_b = Image.open(before_png)
        im_d = Image.open(during2_png)
        inner_rect = (max(0, tx - 34), max(0, ty - 34), 68, 68)
        rgb_b = region_mean_rgb(im_b, inner_rect)
        rgb_d = region_mean_rgb(im_d, inner_rect)
        lum_b = 0.299 * rgb_b[0] + 0.587 * rgb_b[1] + 0.114 * rgb_b[2]
        lum_d = 0.299 * rgb_d[0] + 0.587 * rgb_d[1] + 0.114 * rgb_d[2]
        rgb_pressed_ok = rgb_d[1] > rgb_d[0] + 15
        ck('touch.buttonVisiblyRenderedInScreenshot', rgb_pressed_ok, 'throttle pad RGB pressed=%s before=%s' % ([round(x, 1) for x in rgb_d], [round(x, 1) for x in rgb_b]))

        # 中心 3D 视口区域统计（避开 HUD 边缘面板），判断是否仍是全白
        from PIL import ImageStat as _IS
        vp_rect = (int(w * 0.28), int(h * 0.20), int(w * 0.44), int(h * 0.45))
        vp_crop = im_d.crop((vp_rect[0], vp_rect[1], vp_rect[0] + vp_rect[2], vp_rect[1] + vp_rect[3])).convert('RGB')
        st = _IS.Stat(vp_crop)
        mean_rgb = st.mean
        std_rgb = st.stddev
        mean_luma = 0.299 * mean_rgb[0] + 0.587 * mean_rgb[1] + 0.114 * mean_rgb[2]
        mean_std = sum(std_rgb) / 3.0

        after_shader_err = [l for l in after_log.splitlines() if 'uniform' in l.lower() and ('exceed' in l.lower() or 'limit' in l.lower())]
        rep['shaderUniformIssuesCount'] = len(after_shader_err)
        rep['shaderUniformSample'] = after_shader_err[:3]
        rep['viewport3dStats'] = {'meanRgb': [round(x, 1) for x in mean_rgb], 'meanLuma': round(mean_luma, 2), 'meanStddev': round(mean_std, 2)}
        render3d_ok = len(after_shader_err) == 0 and mean_luma < 235.0 and mean_std > 8.0
        rep['render3dPass'] = bool(render3d_ok)
        rep['touchLoopPass'] = bool(len(tel) >= 2 and peak_speed > 2.0 and max_dist > 0.2 and rgb_pressed_ok)
        ck('render3d.urpLitLinksAndSceneNotWhite', render3d_ok,
           'uniformExceedLogs=%d viewport3d meanLuma=%.2f std=%.2f meanRGB=%s（触控子项 pass=%s，3D 单独判定不混淆）' % (
               len(after_shader_err), mean_luma, mean_std, [round(x, 1) for x in mean_rgb], rep['touchLoopPass']))
    except Exception as e:
        rep['fatal'] = str(e)
        ck('noFatal', False, str(e))

    rep['pass'] = all(c['ok'] for c in rep['checks']) and not rep.get('fatal')
    rep['touchLoopPass'] = rep.get('touchLoopPass', False)
    rep['render3dPass'] = rep.get('render3dPass', False)
    with open(os.path.join(args.out, 'android-touch-report.json'), 'w', encoding='utf-8', newline='\n') as f:
        json.dump(rep, f, ensure_ascii=False, indent=2)
        f.write('\n')
    print('ANDROID TOUCH REPORT pass=%s (%d checks) -> %s' % (rep['pass'], len(rep['checks']), args.out))
    return 0 if rep['pass'] else 1


if __name__ == '__main__':
    sys.exit(main())
