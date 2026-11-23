# 梁-土耦合可复现算例（Geo2D twin + equalDOF）

给 Edward / Leo：验证「土 ndf=2 + 梁孪生 ndf=3 + equalDOF 1 2 + Penalty」是否可疑。
**未改任何生产 src 代码**；仅本目录独立 Tcl。

## 环境

- OpenSees: `artifacts/solvers/OpenSees.exe`（本机跑时为 3.8.0）
- 工程根: 仓库根目录
- 重跑（PowerShell，分号分隔）:

```powershell
$ose = $env:GEO2D_OPENSEES_EXE
$dir = "examples/beam_soil_coupling"
New-Item -ItemType Directory -Force -Path "$dir/out" | Out-Null
Push-Location "$dir/out"
& $ose "$dir/01_pure_cantilever.tcl" 2>&1 | Tee-Object "$dir/out/01_pure_cantilever.log"
& $ose "$dir/02_min_twin_equalDOF.tcl" 2>&1 | Tee-Object "$dir/out/02_min_twin_equalDOF.log"
& $ose "$dir/03_wall_in_soil.tcl" 2>&1 | Tee-Object "$dir/out/03_wall_in_soil.log"
& $ose "$dir/04_ss_beam_on_soil.tcl" 2>&1 | Tee-Object "$dir/out/04_ss_beam_on_soil.log"
& $ose "$dir/05_diag_penalty_vs_transf.tcl" 2>&1 | Tee-Object "$dir/out/05_diag_penalty_vs_transf.log"
Pop-Location
```

## Tcl 约定（对齐生产 TclStructElems / TclMixedDof）

| 项 | 做法 |
|----|------|
| 土 | `model basic -ndm 2 -ndf 2` + SSPquad PlaneStrain |
| 梁孪生 | `node` tag = `10000000 + 土节点`，先切 `ndf 3` 再建，再切回 `ndf 2` |
| 耦合 | `equalDOF soil twin 1 2`（仅平动）；写前 `setNodeDisp twin … -commit` |
| 梁 | `geomTransf Linear 1` + `elasticBeamColumn` |
| 约束 | 混 ndf：`constraints Penalty 1.0e12 1.0e12` |
| 收敛 | `test NormUnbalance …`（不用 NormDispIncr 配 Penalty） |
| 求解 | BandGeneral + RCM + Newton |

## 总判

**基本合理（耦合实现本身不可疑）。**

证据：纯梁解析吻合；孪生 equalDOF 土/孪生 ux,uy 差 ≤ ~3e-8（Penalty 柔度量级）；弯矩非零且相对自由梁/简支梁参考值落在土体分担后的合理区间；墙顶位移方向正确。

若生产侧仍见「弯矩≈0 / 位移怪」，优先查：**阶段开挖后未 setNodeDisp 对齐**、**Penalty + NormDispIncr 假收敛**、或**后处理读错节点/截面**，而不是 twin 编号或 geomTransf 公式本身。

## 各算例数字表（本机一次跑）

### 1) `01_pure_cantilever.tcl` — 纯梁对照

- 悬臂 L=10 m，P=1000 N 顶端水平，E=3e10，I=0.010416667，A=0.5，10 段
- ANALYZE_RC=0，VERDICT=PASS_beam_OK

| 量 | FE | 理论 | 相对误差 |
|----|----|------|----------|
| 顶端 ux | 1.0666666e-3 | PL³/(3EI)=1.0666666e-3 | ~0 |
| 底端 M | 10000 | PL=10000 | ~1e-16 |

→ **beam 单元本身 OK。**

### 2) `02_min_twin_equalDOF.tcl` — 最小土-梁

- 4×4 SSPquad，Esoil=3e7；左侧竖梁孪生；墙顶土节点水平 P=1000
- ANALYZE_RC=0，VERDICT=PASS_equalDOF_consistent_moment_nonzero

| 量 | 值 |
|----|----|
| MAX \|ux_s−ux_t\| | 7.5e-10 |
| MAX \|uy_s−uy_t\| | 2.7e-10 |
| 墙顶 ux | 3.85e-5 m |
| MAX \|M\| | 2069 N·m |
| 自由悬臂 M_ref=P·H | 4000 |
| M / M_cant | 0.52 |

→ equalDOF 一致；土分担后弯矩约半自由悬臂，量级合理。

### 3) `03_wall_in_soil.tcl` — 竖墙嵌土（支护简化）

- 12×8 m 土，Esoil=5e7；左墙 H=8；墙顶水平 5000 N + 地表 q=10 kPa
- ANALYZE_RC=0，VERDICT=PASS_wall_coupling_reasonable

| 量 | 值 |
|----|----|
| MAX dux / duy（土−孪生） | 1.4e-8 / 2.7e-8 |
| 墙顶 ux / uy | +1.44e-4 / −8.17e-6 m |
| MAX \|M\| | 2.25e4 N·m |
| M_cant=Ptop·H | 4.0e4 |
| M / M_cant | 0.56 |

→ 墙顶朝加载侧移动、有沉降；弯矩非零；equalDOF 残差为 Penalty 量级。

### 4) `04_ss_beam_on_soil.tcl` — 水平梁嵌土

- 梁在土顶，跨中竖向 P=20000 N；对照纯简支 δ=PL³/(48EI)、M=PL/4
- ANALYZE_RC=0，VERDICT=PASS_ss_beam_soil_stiffer_than_pure

| 量 | FE | 纯简支参考 | 比 |
|----|----|------------|---|
| 跨中 uy | −5.09e-4 m | 3.16e-3 m | 0.16 |
| MAX \|M\| | 1.20e4 | 4.0e4 | 0.30 |
| equalDOF max duy | 1.5e-8 | — | — |

→ 土支承使挠度与弯矩均明显小于纯梁，符合预期。

### 5) `05_diag_penalty_vs_transf.tcl` — 对照

**5a** 无连续体、仅土节点+孪生悬臂（同 `tests/_tcl_mech_m3b/cantilever` 参数），Penalty：

| 量 | FE | 理论 | 误差 |
|----|----|------|------|
| tip ux | 2.6052e-3 | 2.6042e-3 | 0.04%（Penalty 柔度） |
| M_base | 1.00000e5 | 1e5 | ~1e-12 |

**5b** 与算例 2 同网格，改用 `Transformation` + `NormDispIncr`：ANALYZE_RC=0，MAX\|M\|≈2069（与 Penalty 几乎相同）。

→ 在**单阶段弹性、无开挖初位移**下 Transformation 也可通；生产注释里的「弯矩变 0」更可能出在 **Penalty+NormDispIncr 假收敛 / 缺 setNodeDisp** 的阶段工况，而非 twin/equalDOF 几何本身。

### 附：已有 `tests/_tcl_mech_m3b/cantilever`

- Transformation，无 continuum：tip ux=0.00260417 与理论一致；土节点与孪生 ux 完全相同。
- 旧 `staged_wall/staged.tcl` 仍写 Transformation；现行生产 `TclMixedDof` 对混 ndf 已改为 Penalty。

## 若仍怀疑生产结果时查什么

1. **equalDOF**：只锁 1 2；θ 未错误 fix（除用户指定端固转）
2. **Penalty**：混 ndf 必须 Penalty；配 **NormUnbalance**，勿 NormDispIncr
3. **孪生**：`10000000+soil`；开挖后建梁须 `setNodeDisp twin ← soil -commit` 再 equalDOF
4. **geomTransf**：Linear + elasticBeamColumn 已由算例 1/5a 验证
5. **后处理**：读孪生节点位移 / `eleResponse localForce` 的 M 分量（本算例为分量 index 2 与 5）

## 文件清单

- `01_pure_cantilever.tcl`
- `02_min_twin_equalDOF.tcl`
- `03_wall_in_soil.tcl`
- `04_ss_beam_on_soil.tcl`
- `05_diag_penalty_vs_transf.tcl`
- `out/*.log`（本地跑出的日志，可不入库）
- `README.md`（本文件）