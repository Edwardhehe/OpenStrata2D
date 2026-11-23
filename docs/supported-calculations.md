# 当前支持的计算与验证情况

日期：2026-11-04。

只把 **软件自己写出的 Tcl** 当作验证。两条路算数：

- 测试里调用 `Tcl*Writer`（`src/Geo2D.App/Services/Tcl/`）再交给 `OpenSees.exe`
- 算例经 `examples/product_solve.py` 调用 `OpenStrata2D.exe`（`--params --mesh --solve`），由程序剖分并写出 Tcl

手写 Tcl、已不在仓库里的 Python 测试、以及和现行写出器对不上的旧报告，不记为通过。

允许的搭配：非线性土体只有摩尔-库仑、硬化土，彼此不能同场，只能各自再配弹性土。Drucker-Prager 已从产品移除，旧工程可以打开，求解会拒绝，不会改成摩尔-库仑或弹性。静力不加 K0，荷载组里有自重才加自重。强度折减的土体不能是弹性；弹性只用于梁和桁架。界面上的结构只有桁架和梁。

---

## 静力

| 计算 | Tcl 从哪来 | 状态 |
|---|---|---|
| 全弹性，侧限土柱自重 | `TclTheoryE2ETests.RunElastic` → `TclElasticStaticWriter` | **经过验证**。测试门限：竖向应力相对误差 8%，水平应力 12%，顶面位移 8%（`CheckColumnMechanic`）。入库报告记顶面 uy = −0.00349797 m，与一维侧限公式一致。本次未重跑。 |
| 全弹性，矩形自重 | `examples/rect_gravity/run.py` → `OpenStrata2D.exe` | **经过验证**。`results/compare.json`：理论 21.8623 mm，计算 −21.8623 mm，相对误差 **0%**。 |
| 全弹性，顶面地基梁 + 跨中集中力 | `examples/foundation_beam_ps/run.py` → `OpenStrata2D.exe` | **经过验证**。`results/compare.json`：地表沉降相对误差约 **1.5×10⁻⁷ %**，梁弯矩相对误差约 **2.4×10⁻⁷ %**。 |
| 全弹性，条形荷载 | `examples/strip_load/run.py` → `OpenStrata2D.exe` | **未做理论验收**。说明写明绝对沉降随域深变化，只做应力扩散形态，没有相对误差。 |
| 摩尔-库仑（屈服面内）侧限土柱自重 | `TclTheoryE2ETests.RunMc` → `TclDpStaticWriter` | **经过验证**。与弹性同一公式。测试门限：位移 12%，竖向应力 8%，水平应力 12%。入库报告记与弹性解一致。本次未重跑。 |
| 摩尔-库仑静力 | 写出器 `TclDpStaticWriter`（历史脚本名 `dp_static.tcl`）写 `nDMaterial MohrCoulomb` | **没有单独的 Drucker-Prager 行。** 该本构已移除，求解拒绝。 |
| 硬化土 + 弹性，侧限土柱竖向平衡 | `TclTheoryE2ETests.RunMixed` → `TclMixedStaticWriter` | **经过验证**。只核 \(\lvert\sigma_y\rvert=\rho g(H-y)\)，相对误差门限 **20%**。水平应力不对照。本次未重跑。 |
| 全硬化土静力，自重从 0 加到 1 | 现行 `TclHsStaticWriter` 不写 K0，自重从 0 加到 1 | **理论对照通过，工程精度另说**。`TclTheoryE2ETests.RunHsStatic` 只核竖向平衡 σyy 的绝对值等于 ρg(H−y)，相对误差门限 **20%**，水平应力不对照。另有用 `OpenStrata2D.exe` 跑多层土柱的记录：自重加到约 23%（`t=0.229`）后位移增量 0.00013，大于界面准则 0.0001 而 `STATIC_FAIL`——那是收敛准则层面的限制，与本行竖向平衡是两回事。 |

## 施工阶段

| 计算 | Tcl 从哪来 | 状态 |
|---|---|---|
| 弹性，初始自重；下一阶段荷载不变 | `TclTheoryE2ETests.RunStaged` → `TclStagedWriter` | **经过验证**。弹性选 K0 时程序改成重力加载。阶段 0 与弹性土柱同一门限（位移 12%，应力 8%/12%）。无变化阶段的竖向应力漂移不超过 0.1% 或 100 Pa。本次未重跑。 |
| 弹性，多层逐步卸土、逐步填土 | `examples/staged_layered_column/run.py` → `OpenStrata2D.exe` | **经过验证**。相对误差 **0.00%**。卸土坑底回弹 15.741 mm、再挖后 10.785 mm；填土完成后原地面 −10.785 mm，填土顶 −35.563 mm。 |
| 摩尔-库仑，同上卸土和填土 | 同上，`OpenStrata2D.exe` | **经过验证**。应力在屈服面内，与弹性共用 \(E_{oed}\)，相对误差 **0.00%**。 |
| 摩尔-库仑，分层超载与一次回填 | `examples/mmc_layered_backfill/run.py` → `OpenStrata2D.exe` | **经过验证（存档）**。`results/compare.json`：超载 13.9286 mm、回填界面 13.6639 mm，相对误差约 **0**（1×10⁻¹⁴ 量级）。现行写出为真摩尔-库仑插件。本次没有重跑。 |
| 摩尔-库仑悬臂开挖、排桩加支撑 | `examples/mmc_cantilever_excavate/run.py`、`mmc_pile_strut_pit/run.py` → `OpenStrata2D.exe` | **当前不收敛，未理论验收。** 两个 `run.py` 都是 `init=none`。墙在后一阶段激活时 `ANALYZE_RC=-3`（悬臂的 `scripts/params_staged.json` 写成 `init=k0`，和 `run.py` 不是同一条入口）。历史墙顶位移约 −2.63 mm、−0.25 mm 不是这次复算，Rankine 粗估不算通过。 |
| 硬化土，单层土柱 K0 后再加 20 kPa | `TclTheoryE2ETests.RunHsStaged` → `TclHsStagedWriter` | **测试仍按现行施工阶段写出器生成 Tcl**。门限：阶段 0 的 K0 应力相对误差 **5%**，位移文件为 0；超载后竖向应力相对误差 **3%**。入库报告记为通过。本次没有重跑这条单层算例。 |
| 硬化土，多层逐步卸土、逐步填土 | `examples/staged_layered_column/run.py` → `OpenStrata2D.exe` | **不通过**。初始地应力 100 次牛顿迭代后位移增量 0.086（准则 0.0001），`K0_FAILED`。卸土末级地表竖向位移 −10.6 mm（方向与回弹不符）。填土三段位移都是 0，`STAGED_FAIL`。 |
| 硬化土悬臂桩 | `examples/hs_cantilever_pile/run.py` → `OpenStrata2D.exe` | **没有理论误差**。说明只约定几何和参数。 |

## 边坡稳定（强度折减）

| 计算 | Tcl 从哪来 | 状态 |
|---|---|---|
| 摩尔-库仑或硬化土折减 | `SrmCsharpSolve` 会写出试算 Tcl | **没有和理论安全系数对照的现行测试。** `examples/slope_cut_srm` 当前不收敛（`run_slope_cut_srm.py` 为 `init=none`，真 MC 开挖 `ANALYZE_RC=-3`）。旧文档 Fs=0.95（45° 坡）来自已删除的 `tests/verify_srm.py`，不计入。现有 C# 测试只检查搜索过程和结果文件能不能写入。Drucker-Prager 折减已移除。 |
| 弹性土做强度折减 | — | **不支持**。程序直接报错。弹性只允许用在梁、桁架上。 |

## 稳态渗流

| 计算 | Tcl 从哪来 | 状态 |
|---|---|---|
| 一维水平渗流，左右水头 10 m 与 0 | `TclTheoryE2ETests.RunSeepage` → `TclSeepageSteadyWriter` | **经过验证**。每个节点水头与线性理论之差不超过 **1×10⁻⁶ m**。 |
| 分层串联、堤坝绕流 | `docs/seepage-classic-compare/report.md` | **不计入本次**。该报告日期是 2026-10-21，对应的 Python 测试已不在仓库，不能确认 Tcl 仍由现行写出器生成。 |

## 特征值

| 计算 | Tcl 从哪来 | 状态 |
|---|---|---|
| 弹性土柱，一阶轴向特征值 | `TclTheoryE2ETests.RunEigen` → `TclEigenModalWriter` | **经过验证（门限）**。相对误差不超过 **8%** 即通过。入库报告写理论 λ=3459.9 且该次运行通过，没有留下当次误差百分数。本次未重跑。 |
| 摩尔-库仑、硬化土的特征值 | 写出器把摩尔-库仑按 E/ν、硬化土按 \(E_{ur}\) 做弹性等价。Drucker-Prager 不参与，求解直接拒绝 | **没有理论误差**。 |
| `examples/eigen_column` 的 0.16% | 目录里的 `run_model.tcl` 是手写的 | **不计入**。不是软件生成的 Tcl。 |

## 结构

界面上只有桁架和梁。

| 计算 | Tcl 从哪来 | 状态 |
|---|---|---|
| 弹性土 + 梁（地基梁） | 见上面地基梁一行，`OpenStrata2D.exe` | **经过验证**。弯矩相对误差约 **2.4×10⁻⁷ %**。 |
| 桁架、梁的其它工况 | 写出器单测只检查 Tcl 里有没有 `elasticBeamColumn` / `truss` | **没有理论误差**。 |
| `examples/beam_soil_coupling`、`examples/rankine_wall` | 说明写明是手写 Tcl，只用同一个 `OpenSees.exe` | **不计入**。 |

## 本构点试算（不是整道求解）

`examples/hs_oedometer/run.py` 自己拼 Tcl，不经过 `TclHsStaticWriter` 或 `OpenStrata2D.exe`。

| 量 | 相对误差 | 是否算产品验证 |
|---|---|---|
| m=0 时卸载、再加载割线 vs Mur | 0.00% | 否。手写 Tcl。 |
| m=0 时主加载末段 vs Eoed | 42.65% | 否。而且和 Eoed 对不上。 |
| m=0.5 卸载割线 vs Mur | 15.08% | 否。 |

## 明确不支持、因此没有验证

- 摩尔-库仑、硬化土彼此同场。
- Drucker-Prager（已移除；求解拒绝，不自动改成本构）。
- 静力写 K0。
- 强度折减使用弹性土。
- 界面上没有的结构：p-y、只受压桁架、支撑弹簧、锚杆、植入式构件、桩模板。求解器旧代码路径里可能还认识其中一部分，界面不能建，本文不把它们算成已支持。
