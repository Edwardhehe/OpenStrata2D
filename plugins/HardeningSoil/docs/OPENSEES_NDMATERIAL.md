# HardeningSoil → 真 OpenSees nDMaterial（官方运行时插件路径）

## 官方依据

OpenSees Wiki **[Add A New Material](https://opensees.berkeley.edu/wiki/index.php/Add_A_New_Material)**：

> materials are added at **run-time** and not at compile time.

本工程走 Wiki 所列 **nDMaterial C** 路径：`HardeningSoil.dll` 导出 C `matObject` / `matFunct`，由 `OpenSees.exe` 经 `getLibraryFunction` + `setGlobalPointers` 加载，内核用 **`WrapperNDMaterial`** 包成真正的 `NDMaterial`，供 `quad` / `SSPquad` 使用。

**不必重编 OpenSeesPy / opensees.pyd。**  
pip 的 `openseespywin` 3.8 **无** `ops.plugin`，无法把 DLL 热注册进 Python 解释器。

## 默认求解（唯一）

| 项 | 值 |
|----|-----|
| 软件默认 | **仅** `OpenSees.exe` + `HardeningSoil.dll`（Tcl nDMaterial） |
| 初应力 | 默认每单元 K0 超载应力 + `timeSeries Constant` 重力（软土零应力自重可收敛） |
| 求解 | C# 写 Tcl，`OpenSees.exe` 加载 `HardeningSoil.dll`。不使用 ctypes 回退。 |

已移除：`GEO2D_HS_SOLVER=ctypes` / `auto` 静默回退。若仍设置该环境变量，求解入口会打日志并忽略，仍走 nD。

```tcl
nDMaterial HardeningSoil $tag E50 Eoed Eur m c phi psi nu pref K0nc Rf Ei alpha Hpp gamma07 G0 [rho [sxx syy s33 sxy]]
element quad $ele $n1 $n2 $n3 $n4 $thick PlaneStrain $tag
timeSeries Constant 1   ;# 与 K0 初应力匹配
```

## 用户一键用法

1. 使用已编译的 `plugins/HardeningSoil/build/windows/HardeningSoil.dll`（源码在 `cpp/`、`fortran/`、`vendor/`；重编：`.\plugins\HardeningSoil\build_windows.ps1`）
2. 指向 OpenSees 3.8.x Tcl：`$env:GEO2D_OPENSEES_EXE = "...\OpenSees.exe"`（或 PATH）
3. DLL 目录与 MinGW runtime（`C:\msys64\ucrt64\bin`）由驱动自动加入 PATH
4. Geo2D 静力 / 施工阶段 / 独立与阶段末 SRM：**只走 nD**

## 已迁到 Tcl nD 的能力

| 能力 | 状态 |
|------|------|
| 排水静力 PlaneStrain quad + K0 IC | 是（默认） |
| 施工阶段：重力 → 开挖/`remove element` / 激活 / change_mat | 是（默认；阶段 0 K0 IC） |
| 独立 SRM（每次试验重建重力平衡） | 是（经 `solve()` → nD） |
| 阶段末耦合 SRM | 是（nD 静力折减试验） |

## 明确不支持（报错，不回退 ctypes）

| 项 | 说明 |
|----|------|
| 完整 ISA / K0 私有节点 Wrapper | Tcl 用材料初应力近似；非 StagedSolver ISA |
| 弹性支座 / 强制位移 | Tcl 尚未写 `zeroLength` / `sp` |
| 开挖 Frelease 斜坡卸载 | OpenSees `remove element` 语义不同 |
| 梁 / 桁架 / 桩混用 | 仅纯土体 quad |
| 渗流 / QuadUP | 未接 |
| 单元应力写入 VTU | 位移已落地；应力场多为占位（后续 `eleResponse`） |

## 独立校验（非默认）

```powershell
# 论文三轴单点：examples/hs_paper_validation/triaxial_ctypes_cd.py
```

## 冒烟

```powershell
$env:GEO2D_OPENSEES_EXE = "D:\path\to\OpenSees3.8.0\bin\OpenSees.exe"
$env:PATH = "$(Resolve-Path .\plugins\HardeningSoil\build\windows);C:\msys64\ucrt64\bin;$env:PATH"
# 单元级
& $env:GEO2D_OPENSEES_EXE .\plugins\HardeningSoil\smoke\smoke_hs_ndmaterial_quad.tcl
# 期望 ANALYZE_RC=0
# Geo2D 静力 e2e / 阶段+SRM（仓库根、.venv）— 默认 nD + K0 IC
.\.venv\Scripts\python.exe .\plugins\HardeningSoil\smoke\smoke_geo2d_e2e_hs_static.py
.\.venv\Scripts\python.exe .\plugins\HardeningSoil\smoke\smoke_hs_stages_srm.py
```

## 自重位移量级说明

Tcl nD 默认每单元 K0 初应力 + 	imeSeries Constant + 一步 LoadControl 1.0。
Gauss 点级 ctypes K0 IC 更细，同网冒烟：nD K0+Constant 约 uy≈−17 mm（4×2 网、E50=30 MPa）；ctypes 历史约 −4 mm（Gauss 点 K0 更细）。量级同阶、非位错。
应力 VTU 在 nD 路径仍多为占位 0。

## 阶段末耦合 SRM

阶段/开挖 Tcl nD 已通。耦合 SRM 每次试验重建 OpenSees 进程；折减后本构较慢时可能超时返回 Fs=None（冒烟记 WARN）。独立 reduce_strength 公式仍校验。后续可加长 timeout 或 SRM 专用 FixedNumIter。
