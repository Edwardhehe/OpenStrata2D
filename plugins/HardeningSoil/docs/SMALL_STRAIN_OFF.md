# 关闭小应变（官方）

来源：https://github.com/j-machacek/numgeo-hardening-soil-bricks/blob/main/docs/parameters.md

- 模型始终需要 **nprops = 16**（含 `gamma07`、`G0`），Tcl/`nDMaterial HardeningSoil` 同样 16 参。
- **关闭小应变扩展的官方写法**：令 `G0 = Gur_ref = Eur / (2(1+ν))`。
  > Setting `G0 = Gur_ref` degenerates the model exactly to the base Hardening Soil (MN) model —
  > a convenient way to disable the small-strain extension without switching models.
- 约束：`G0` 不得小于 `Gur_ref`；仅当 `G0 > Gur_ref` 时要求 `gamma07 > 0`。
- **禁止** 用 `G0 = 0` 作为哨兵（会触发 error stop）。

Fortran 同源注释（`numgeo_hardening_soil_MN_bricks_.f90`）：
- `For G0ref = Eur_ref/(2(1+nu)) the extension degenerates to the base Hardening Soil model.`
- `For G0 = Gur all string lengths and stiffness proportions vanish (degeneration to the base HS model).`

Geo2D UI：`useSmallStrain` 默认 false → 写出时强制 `G0 = Eur/(2(1+nu))`；勾选后才用用户 `G0`/`gamma07`。
