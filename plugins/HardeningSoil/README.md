# HardeningSoil（Geo2D 插件）

> **求解**：`OpenSees.exe` + `HardeningSoil.dll`。详见 `docs/OPENSEES_NDMATERIAL.md`。与引入的 numgeo 本构是否一致，见 `docs/本构一致性.md`。论文三轴单点试验在 `examples/hs_paper_validation/`。

- 挂载方式与 MohrCoulomb 相同：`HardeningSoil.dll` 导出 `HardeningSoil` + `setGlobalPointers`，OpenSees.exe 按材料名 LoadLibrary。
- 源码：`cpp/`（C nDMaterial 包装）、`fortran/hs_c_api.f90`、`vendor/numgeo-hs-bricks/`（BSD-3-Clause）。
- 编译：`.\plugins\HardeningSoil\build_windows.ps1`（需 MSYS2 ucrt64 的 gfortran + g++）。产物：`build/windows/HardeningSoil.dll`。

| 项 | 状态 |
|----|------|
| 静力 Tcl nD + K0 IC | 默认 |
| 施工阶段 / SRM Tcl divert | 默认；不支持则明确报错 |
| 软土自重 | Tcl 每单元 K0 初应力 + Constant 重力 |

参数顺序：

`E50, Eoed, Eur, m, c, phi(deg), psi(deg), nu, pref, K0nc, Rf, Ei, alpha, Hpp, gamma07, G0`

可选初应力（DLL 已支持）：`[rho sxx syy s33 sxy]`

## 本构验证

务实核对（论文 oedometer/CTC、Mur、小应变开关、Tcl 写出）见 [verification/](./verification/)（[REPORT.md](./verification/REPORT.md)）。
