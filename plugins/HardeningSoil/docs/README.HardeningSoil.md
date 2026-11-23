# HardeningSoil（Geo2D 插件）

> **求解**：`OpenSees.exe` + `HardeningSoil.dll`。详见 `docs/OPENSEES_NDMATERIAL.md`。论文三轴单点试验在 `examples/hs_paper_validation/`。

源码在 `cpp/`、`fortran/`、`vendor/numgeo-hs-bricks/`。Windows 编译：`.\plugins\HardeningSoil\build_windows.ps1`。

| 项 | 状态 |
|----|------|
| 静力 Tcl nD + K0 IC | 默认 |
| 施工阶段 / SRM Tcl divert | 默认；不支持则明确报错 |
| 软土自重 | Tcl 每单元 K0 初应力 + Constant 重力 |

参数顺序：

`E50, Eoed, Eur, m, c, phi(deg), psi(deg), nu, pref, K0nc, Rf, Ei, alpha, Hpp, gamma07, G0`

可选初应力（DLL 已支持）：`[rho sxx syy s33 sxy]`
