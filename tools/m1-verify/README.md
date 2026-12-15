# tools/m1-verify · M1 验收自动化

两套离线可复跑的脚本：把 M1 验收项里「要人到现场点」的部分变成一条命令。

| 脚本 | 作用 | 产物 |
| --- | --- | --- |
| `perf_sampler.py` | 连设备 → 可选安装 → 启动 → 采帧率 / 内存曲线 / 首屏 / 崩溃 ANR 卡死穿模 / 温度电量 | `<outdir>/m1-perf-report.md`、`m1-perf-data.json`、`raw/*` |
| `evidence_index.py` | 扫描工程内约定的证据落点，生成《M1 验收包索引》 | `验收/M1/验收包索引.md`、`验收/M1/验收包索引.json` |

依赖：**Python 3.9+ 标准库**（不需要 pip 装任何东西）+ **adb**（本机 `D:\Androidsdk\platform-tools\adb.exe`，脚本已内置为默认值，可用 `--adb` 覆盖）。

## 一、性能采样器

```powershell
# 模拟器短时验证（60 秒）
python tools/m1-verify/perf_sampler.py --serial emulator-5554 --duration 60 --mem-interval 20

# 真机完整 M1 采集（中端档，30 分钟 × 10 局）
python tools/m1-verify/perf_sampler.py --serial <真机序列号> --tier mid `
    --apk game/Build/Android/ShenzhenEbikeSim.apk --install `
    --duration 1800 --sessions 10 --mem-interval 300

# 只看帮助
python tools/m1-verify/perf_sampler.py --help
```

常用参数：

| 参数 | 说明 |
| --- | --- |
| `--serial` | adb 设备序列号；缺省时若只有一台在线设备会自动选中 |
| `--package` | 应用包名，默认 `com.szdq.shenzhenebike` |
| `--activity` | 启动 Activity，默认 `com.unity3d.player.UnityPlayerActivity` |
| `--apk` + `--install` | 采集前 `adb install -r` 安装 |
| `--duration` | 每局采集时长（秒），默认 60 |
| `--sessions` | 连跑局数；「连续 10 局」用 10 |
| `--mem-interval` | 内存 / 电量 / 温度采样间隔（秒），默认 300（5 分钟） |
| `--tier` | 设备档位 `high/mid/low`；不声明则性能项一律记「未验证」 |
| `--cruise-command` | 输入注入命令（模拟自动巡航），如 `"input swipe 500 1600 500 900 400"` |
| `--first-frame-marker` / `--clipping-marker` | logcat 里的首帧 / 穿模标记正则 |
| `--outdir` | 输出目录，缺省 `验收/M1/性能采样/<时间戳>` |

采集口径：

- **帧率**：`dumpsys SurfaceFlinger --latency <应用图层>` 取图层 present 时间戳（与设备单调时钟同源，不受宿主时钟偏差影响）；拿不到时回退 `dumpsys gfxinfo <包名> framestats`。
- **1% low**：帧间隔排序后取 1 分位再换算 fps；**最低帧**：帧间隔最大值换算 fps。
- **draw call / 三角形**：从 logcat 里解析应用侧输出的统计（`Draw Calls: N`、`Triangles: N`）。应用没输出时记为「未验证」，不是 0。
- **内存曲线**：`dumpsys meminfo` 的 PSS / RSS / Java / Native，每 `--mem-interval` 一个点。
- **首屏**：`am start -W` 的 `WaitTime` 为主口径，SurfaceFlinger 首帧与 logcat 标记为交叉校验；误差来源写在报告第 4 节。
- **崩溃 / ANR / 卡死 / 穿模**：logcat crash buffer、`am_anr` 事件、采样窗口内无新帧超时、logcat 穿模标记。
- **温度 / 电量**：`dumpsys thermalservice`（不可用时读 sysfs 热区）、`dumpsys battery`。

**模拟器数据的处理**：报告与索引都会把模拟器数据标成「未覆盖（模拟器数据，不作基线）」，绝不计入通过（需求文档 12.10）。

## 二、验收证据汇总器

```powershell
python tools/m1-verify/evidence_index.py
```

验收项来源是 `规划/M1-内容型垂直切片-设计方案.md` 的表 A（19 条）与表 B（31 条），
「证据落点」列里的路径候选逐个到仓库里找；找不到的显式列为缺证据。

判定口径：

| 状态 | 含义 |
| --- | --- |
| 已覆盖 | 证据文件存在、有内容、不是模拟器数据（仍需人工签字） |
| 未覆盖 | 有证据但不合格：模拟器数据、文件自述未验证、只覆盖一部分 |
| 未验证 | 证据存在但明确标注未验证 |
| 缺证据 | 约定落点里找不到文件 |

索引同时盘点约定落点（`game/Logs/m1-*.json`、`验收/M1/**`、`.build-logs/*.log`、`经验沉淀/*.md`）、
列出缺失证据、列出孤儿证据（存在但没被任何验收项引用的文件），并单列**必须人工完成**的验收项。

## 三、已知阻塞

- 本机模拟器 AVD（`sz_ebike_api37`，x86_64）只支持 `x86_64, arm64-v8a`，
  而当前 Android 包只出 `armeabi-v7a`，装不上（`INSTALL_FAILED_NO_MATCHING_ABIS`）。
  要在模拟器上跑本项目，需要重新出包时把 `Player Settings → Target Architectures` 勾上 **ARM64**（或 **x86_64**）；
  否则用真机。详见 `经验沉淀/2026-12-14-性能采样与验收包自动化.md`。
- `fixtures/frame-probe.html` 是给采样器做链路验证用的动画页（浏览器里连续出帧），
  配合 `python -m http.server 8765 --bind 0.0.0.0` 与 `--intent-url http://10.0.2.2:8765/frame-probe.html` 使用。
