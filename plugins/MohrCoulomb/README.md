# MohrCoulomb OpenSees nDMaterial 插件

平面应变 Mohr–Coulomb（真六棱锥），供 OpenStrata2D 界面材料类型 `MohrCoulomb` 使用。

- 挂载方式与 `HardeningSoil` 相同：`MohrCoulomb.dll` 导出 `MohrCoulomb` + `setGlobalPointers`，OpenSees.exe 按材料名 LoadLibrary。
- Tcl：`nDMaterial MohrCoulomb $tag $c $phiDeg $psiDeg $E $nu $rho`
- 编译：`.\plugins\MohrCoulomb\build\windows\build_windows.ps1 -CopyToArtifacts`
- 详见 `docs/OPENSEES_NDMATERIAL.md`