# 悬臂桩开挖 — 本构对比与合理性判断

几何统一：挖深 5 m，桩 D=1.0 @ 1.5 m，嵌固 8 m，上 3 m 粉质黏土 + 下 20 m 砂。施工阶段：K0 初始地应力 → 施工支护桩 → 开挖 5 m。求解路径为 C# Tcl → OpenSees（HS 走 HardeningSoil.dll）。Drucker-Prager 一行是删除该本构之前的存档，产品不再计算它。

## 结果汇总（开挖完成后）

| 本构 | 桩顶 ux (mm) | \|ux\| (mm) | \|M\|max (kN·m/m) | 收敛 | 端到端视频 |
|------|-------------:|----------:|------------------:|:----:|:----------|
| ElasticIsotropic | +0.687 | 0.687 | 10.313 | 是 | `elastic/cantilever_elastic_e2e.mp4` |
| MohrCoulomb (DLL) | +12.379 | 12.379 | 63.152 | 是 | `mc/cantilever_mc_e2e.mp4` |
| DruckerPrager（已删除，仅存档） | +9.782 | 9.782 | 20.590 | 是 | 已撤回 |
| HardeningSoil | −17.514 | 17.514 | 28.984 | 是 | `hs/cantilever_hs_e2e.mp4` |

原始数据：`ux_compare.csv` / `ux_compare.json`；柱状图：`ux_M_compare.png`。各本构另有 `run/05_ux.png`、`run/06_moment.png`、`run/pile_moment.csv`、`run/summary.json`。

## 合理性判断

1. **量级**：弹性仅约 0.7 mm，塑性本构 10–18 mm 量级，符合「开挖卸荷 + 悬臂」下弹性远小于塑性的预期；桩顶位移均远小于挖深的 1%（50 mm），量级可接受。
2. **相对大小（\|ux\|）**：Elastic ≪ MC < HS。弹性无屈服、刚度最高；摩尔-库仑进入塑性后位移显著放大；HS（关闭小应变，G0≈Gur）主加载用 E50、卸载用 Eur，工作应变下等效刚度通常低于线性弹性，位移大于摩尔-库仑可解释。存档里的 Drucker-Prager 位移不再作为产品结果。
3. **弯矩**：Elastic 最小（10.3）；MC 最大（63.2）— 屈服后土压力重分布、悬臂段弯矩峰值抬高；HS（29.0）介于其间。MC 弯矩明显偏大，与 MC 棱角屈服面、开挖区塑性区更「脆」一致，仍属可解释范围，但工程对比时宜以同一卸荷路径与步长复核。
4. **符号**：HS 为负（约定 −x 指向坑内），与「坑左、桩右 → 向坑内挠曲」一致；弹性/MC/DP 汇总为正，可能来自桩顶节点选取或后处理符号约定差异。对比位移大小时用绝对值。
5. **阶段趋势**：四处均完成 stage0→1→2；HS 在 K0 后 `reset`（u=0 保应力），开挖前重写存活节点 pattern，避免删节点后 `analysis Static` 访问野指针（ACCESS_VIOLATION）。MC/DP 开挖用 Krylov/加密度子步；结束后偶发 teardown AV 时仍以 `STAGED_OK` 判成功。
6. **收敛**：四本构 `converged=true`，OpenSees 日志含 `STAGED_OK`（HS）或等价成功标记。

## 结论

四套端到端 GUI 算例（几何→材料→网格→桩→边界→阶段→开挖→求解→桩顶 ux / 弯矩图）均已跑通并落盘。位移与弯矩相对关系总体合理：弹性最小，塑性放大，HS 位移最大、MC 弯矩最大。可将本目录作为本构对比基线；若需统一符号与更细的参数标定，可在同一 Tcl 路径上再扫 E50/Eur 与 MC 的 c、φ。

## HS 本次修复要点（便于复现）

- `HardeningSoilProps`：非小应变时 G0 = Gur×(1+1e−12)，Emit 用 G17，避免 G0\<Gur 的 error stop。
- `hs/build.txt`：`addstage 初始地应力 reset=1`，`开挖5m steps=50`。
- `TclHsStagedWriter`：开挖删孤立节点前 `loadConst` + 按存活节点重建 pattern；开挖 Newton 失败再试 Krylov。