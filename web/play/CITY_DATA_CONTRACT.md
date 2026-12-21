# city.html 数据契约（`web/play/data/city-route.json`）

- 适用：真实地图开放街区 `web/play/city.html`（`src/city_map.js` 读取；`tools/fetch-city-route.py` 抓取生成）
- 当前数据：`version=1`，生成于 `12/17/2026 17:26:09`；路线 7,773.7 m（OSRM 7,781.1 m / 566 s）；建筑 368、道路 547、绿地 76、水系 17、box 元数据 8。
- 修改数据后必须跑 `node web/checks/city-data-contract.cjs`，并重跑 `city-smoke.cjs`、`iteration-review.cjs`、`device-matrix-review.cjs`。

## 顶部字段

| 字段 | 类型 | 约定 |
| --- | --- | --- |
| `version` | number | 目前固定 `1`；不兼容变更必须升版本并在 `city_map.js` 做分支 |
| `generated` | string | 抓取生成时间（仅展示/留档，不参与逻辑） |
| `sources` | string[] | 至少 2 项：`© OpenStreetMap contributors (ODbL 1.0)`、`OSRM demo server (BSD-2-Clause)`（发布页必须保留署名） |
| `origin` | `{lat,lon}` | 投影原点（路线平均经纬度），米制坐标换算基准 |
| `route` | object | 见下 |
| `counts` | `{buildings,roads,greens,waters,boxes}` | 前四项必须等于对应数组长度；`boxes` 是额外元数据计数，不对应数组 |
| `buildings` | array | 元素 `{c:number[], h:number, k?, n?, t?}`；`c` 为平坦的 `[x,z,...]` 多边形，长度偶数且 ≥6；`h` 为高度（米） |
| `roads` | array | 元素 `{c:number[], w:number, k?, n?, o?}`；`c` 为平坦 `[x,z,...]`，长度偶数且 ≥4（≥6 为路面多边形，4 为双点路段线），`w` 为路宽（米） |
| `greens` | array | 元素 `{c:number[], k?}`；`c` 同上（绿地多边形） |
| `waters` | array | 元素 `{c:number[]}`；`c` 同上（水系多边形） |

坐标约定：`+X` 东、`+Z` 南（`-Z` 北），单位米；`city_map.js` 的 `routeQuery/sampleRoute` 使用 `pts[i] = {x, z, s}`。

## route 对象

| 字段 | 类型 | 约定 |
| --- | --- | --- |
| `name` | string | 路线名（展示） |
| `distance` | number | 路线总长（米），等于 `cum` 末值（容差 ≤0.5 m）；当前 7773.7 |
| `osrmDistance` | number | OSRM 返回距离（米），仅对照，当前 7781.1 |
| `osrmDuration` | number | OSRM 返回预估时间（秒），当前 566 |
| `points` | number[] | 平坦 `[x,z,...]` 米制折线，长度 = `cum.length × 2` |
| `cum` | number[] | 累计里程（米），长度 = `points.length/2`，`cum[0]=0`，单调不减，末值 = `distance` |
| `geo` | number[] | 平坦 `[lon,lat,...]` 经纬度折线（抓取留档/地图对照），长度偶数 |
| `segments` | array | 元素 `{name, dist, maneuver?}`；`dist` 为正数，路段里程按比例映射到累计里程；`name` 可含「无名支路」，`city_map.js` 用前后有名路段兜底 |
| `start` / `end` | `{name, lat, lon}` | 起终点地标 |

## 客户端不变量（断言脚本检查）

1. `counts.*` 与数组长度一致。
2. `route.points.length === route.cum.length * 2`，`cum` 单调不减且首 0 末等于 `distance`。
3. `route.geo` 长度偶数，起终点经纬度在合理深圳范围（lat 22.4–22.7, lon 113.8–114.2）。
4. 建筑/绿地/水系多边形 `c` 偶数长度 ≥6，道路 `c` 偶数长度 ≥4（允许双点路段线），且 `buildings[].h > 0`、`roads[].w > 0`。
5. `segments` 非空、每段 `dist > 0`，所有 `name` 为字符串；总里程与 `distance` 偏差 ≤1%。
6. `sources` 保留 OSM/ODbL 与 OSRM 署名。
7. 哈希对照：Windows 端 `game/Assets/.../city_route.json` 若存在，应与 Web 数据一致（该核对记录在 Windows 验收，不在本静态脚本范围）。

机器可读断言输出：`验收/M0/<当次证据根>/Web成品线/city-data-contract.json`（由 `SZDQ_EVIDENCE_ROOT` 控制）。