# MMC 悬臂开挖（施工阶段）

- 内核：OpenSees Tcl；土：`MohrCoulomb` 写自制插件；墙：beam EI=1.280e+09
- 阶段：init → wall+sur → exc-2m → exc-4m → exc-6m
- Rankine Ka=0.3610；粗估墙顶 δ≈3.33 mm
- FE 末阶段墙顶 ux=-2.626 mm；|FE|/理论≈0.79（量级对照 通过）

## 阶段表

| 阶段 | 墙顶 ux (mm) | 域 max|ux| (mm) | min uy (mm) |
|---|---:|---:|---:|
| stage:0 | -0.005 | 0.020 | -33.140 |
| stage:1 | -0.020 | 0.558 | -38.694 |
| stage:2 | -0.380 | 0.973 | -38.808 |
| stage:3 | -1.477 | 1.638 | -38.954 |
| stage:4 | -2.626 | 2.675 | -39.131 |
