# MMC（修正摩尔-库仑）与 OpenSees 材料对应

| 产品 UI 显示 | 存盘 `type` | OpenSees 命令 | 参数换算 |
|---|---|---|---|
| 摩尔-库仑 | `MohrCoulomb` | `nDMaterial MohrCoulomb $tag $c $phi $psi $E $nu $density` | 真摩尔-库仑插件，不再把 c、φ 换成 Drucker-Prager |
| HardeningSoil | `HardeningSoil` | `nDMaterial HardeningSoil ...`（`HardeningSoil.dll`） | 真硬化土插件 |

## 局限

- 摩尔-库仑由 `plugins/MohrCoulomb` 的 DLL 提供。Drucker-Prager 已从产品移除。
- 本机构建 **无** `InitStressNDMaterial`；施工阶段 `method=k0` 回退 gravity+reset_ref。
- 一维分层压缩理论对比应在 MMC 弹性工作区（高黏聚或小荷载）进行。

## 算例

- `examples/mmc_layered_backfill/` — 分层回填/超载压缩
- （后续）`examples/mmc_cantilever_excavate/` — 悬臂开挖
- （后续）`examples/mmc_pile_strut_pit/` — 排桩+内支撑
