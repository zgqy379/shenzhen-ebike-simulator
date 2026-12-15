# 证据 · CC0 材质 / HDRI 来源与许可核对（机器自检）

<!-- m1-evidence: status=已覆盖 kind=机器自检 -->

- 证据类型：**机器自检**（脚本实跑，退出码 0）+ 原始清单只读转写
- 关联验收项：A11（13.3 范围·资产）；支撑 12.8 台账门禁与「无真实品牌标识」这一侧
- 原始输出留档：`证据/M1/raw/cc0-checksum.txt`（脚本实跑）、`证据/M1/raw/cc0-inventory.txt`（只读转写）
- 被核对对象：`资产/资产清单.json`（15 条 CC0 记录）、`资产/资产清单.csv`、`资产/来源证据/*.license.txt`（15 份）

## 复跑命令

```powershell
cd E:\深圳电鸡模拟器
python "资产\工具\核对校验和.py"
```

退出码：`0`

输出（全部一行，原样）：

```
通过 48，缺失 0，不符 0
```

清单转写命令（只读，不改工程文件）：

```powershell
cd E:\深圳电鸡模拟器
python 证据\M1\tools\collect_readonly_evidence.py
```

退出码：`0`

## 关键内容（原样摘录）

- CC0 资产条数：**15**（`资产/资产清单.json` 的 `记录数`）
- 许可留档：`资产/来源证据/` 下 **15 份** `.license.txt`
- `资产/资产清单.csv`：**53 行**（含表头），表头为 `文件,SHA256,作者,许可,...`
- 逐条来源、作者、许可、SHA-256 全量清单见 `证据/M1/raw/cc0-inventory.txt`，样例：

```
- 资产名：Asphalt 02（材质）
  M1 用途：沥青路面（机动车道与一般路面）
  来源站点：Poly Haven
  来源页面：https://polyhaven.com/a/asphalt_02
  作者：Rob Tuytel (All)
  许可：CC0 1.0 (Public Domain Dedication)（证据：来源证据/asphalt_02.license.txt）
    文件：材质/asphalt_02/asphalt_02_diff_1k.jpg
    SHA256：1aa5ce99f58a625c71d48cfc3e68b65ca85ccb00f39e045c0a928608a0ea25ed
```

- 资产库台账侧（`tools/verify_asset_ledger.py`）另行确认：`texture_cc0` 44 条、`hdri_cc0` 4 条，SHA-256 逐条一致 162 条（见 `证据/M1/资产台账核对.md`）。

## 边界（机器自检 ≠ 人工验收）

- 本证据证明：**每条 CC0 资产都登记了来源站点、来源页面、作者、CC0 许可、许可留档文件与 SHA-256，且清单覆盖的文件校验和全部一致（通过 48 / 缺失 0 / 不符 0）**。
- 不证明「授权文本没有被误读」：许可与署名由人核对，脚本只核对哈希与字段完整性。
- 「画面里不出现真实品牌 / 人物 / 机构标识」是**目检硬门槛**（验收标准 2.3），本证据只能支撑素材侧合规，不能替代逐段目检——细节物表尚未产出（见 `证据/M1/raw/` 之外仍缺 `验收/M1/细节物表.md`）。
