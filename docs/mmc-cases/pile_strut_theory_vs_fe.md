# MMC 排桩+内支撑基坑（施工阶段）

- 内核 OpenSees Tcl；土 MohrCoulomb；墙 beam；支撑 truss
- 阶段：init → wall+sur → exc-2m → **strut1 激活** → exc-4m → exc-6m

| 阶段 | 墙顶 ux (mm) | max|u| (mm) |
|---|---:|---:|
| stage:0 | 0.023 | 33.203 |
| stage:1 | 0.004 | 38.694 |
| stage:2 | -0.356 | 38.807 |
| stage:3 | -0.356 | 38.807 |
| stage:4 | -0.333 | 38.946 |
| stage:5 | -0.255 | 39.105 |

判定：求解完成且 |墙顶 ux|=0.25 mm < 500 mm → 通过
