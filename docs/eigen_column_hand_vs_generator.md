# 土柱特征值对照结论（正式版）

- **复核时间**：2026-10-30 17:15（Asia/Shanghai）
- **对象**：手写最小 Tcl vs 产品生成器 Tcl（`TclEigenModalWriter`）
- **范围**：同参土柱三阶特征值；只读对照 + 本机 OpenSees 重跑；**未改生成器代码、未 push**

---

## 1. 同模型参数

| 项 | 值 |
|---|---|
| 材料 | `ElasticIsotropic`，E=30e6，ν=0.3，ρ=1800 |
| 几何 | W=2，H=10，厚 thick=1 |
| 网格 | nx=1，ny=8（8 个四边形单元，18 节点） |
| 单元 | `enhancedQuad` + `PlaneStrain`（一致质量） |
| 边界 | 底固（ux=uy=1）；左右侧滚（ux=1，uy=0） |
| 求解骨架 | `system BandGeneral` + `numberer RCM` |
| 阶数 | 前 3 阶 |

两边对应同一物理题：平面应变弹性土柱、一致质量、底固侧滚。

---

## 2. 两边实测 λ / f（及是否再跑验证）

**本轮再跑验证：是。**  
本机 OpenSees 3.8.0（由 `GEO2D_OPENSEES_EXE` 或常规安装路径定位）对目录内两个 Tcl **各跑一遍**，读 `EIGEN_LAMBDA` 与 `eigen_values*.out`。

| 阶 | λ（手写 `run_model.tcl`） | f (Hz) | λ（生成器 `generator_eigen.tcl`） | f (Hz) | Δλ |
|---|---|---|---|---|---|
| 1 | 555.3643890127656 | 3.7506725146157835 | 555.3643890127619 | 3.750672514615771 | ~3.8e-12 |
| 2 | 5127.916976699354 | 11.397001992835843 | 5127.916976699351 | 11.397001992835841 | ~2.7e-12 |
| 3 | 14982.696728853780 | 19.48117403239373 | 14982.696728853771 | 19.481174032393724 | ~9.1e-12 |

手写：`constraints Transformation` + `eigen -fullGenLapack 3`。  
生成器：`constraints Plain` + `eigen 3`（默认求解器）。

结论：**三阶 λ/f 在机器精度内一致**（Δλ 量级 1e-12）。与既有背景 f1≈3.7507 Hz 吻合。

---

## 3. 物理是否等价

**是，物理等价。**

- 同一材料、几何、网格拓扑、单元类型（consistent→`enhancedQuad`）、厚度与平面应变。
- 同一边界意图（底固 + 侧滚）。
- 字面上的 `Plain` vs `Transformation`、`eigen` vs `eigen -fullGenLapack` **不改变本算例刚度/质量/约束方程**（无 MP、无弹簧），故特征值一致。

---

## 4. 字面差异清单

| # | 差异 | 手写最小 | 产品生成器（`TclEigenModalWriter`） | 对 λ/f 影响 |
|---|---|---|---|---|
| 1 | 写法展开度 | `set E/nu/rho/thick` 再引用 | 字面量直接写入 | 无 |
| 2 | 约束处理器 | `constraints Transformation` | 无弹簧/无 MP 时写 `constraints Plain`（`TclMixedDof.ConstraintsLine`） | 本算例无 |
| 3 | 特征求解器 | `eigen -fullGenLapack N` | `eigen $numModes`（默认） | 本算例无（Δλ~1e-12） |
| 4 | 后处理输出 | `eigen_values_hand.out` | 固定 `eigen_values.out` / `eigen_modes.out` 并 `puts EIGEN_*` | 无（仅 IO） |
| 5 | 脚本名 | 教学 `run_model.tcl` | 产品默认 `eigen_modal.tcl`（本对照导出为 `generator_eigen.tcl`） | 无 |

其余（材料密度写入、`enhancedQuad`、BandGeneral/RCM、底固侧滚）**两边已对齐**。

---

## 5. 生成器缺口结论

针对本「最小土柱特征值」对照（对照仓内 `TclEigenModalWriter` / `TclMixedDof`，只读）：

| 能力 | 状态 |
|---|---|
| ρ>0 校验 | **已有**（`ValidateDensity`） |
| 一致质量 → `enhancedQuad` | **已有** |
| 集中质量 → `SSPquad`/`quad` | **已有** |
| 底固 / 侧滚等边界 | **已有** |
| 无弹簧纯土体约束行 | **已有**（`Plain`） |
| 强制写 `-fullGenLapack` | **未写**（非缺口：默认求解器本算例结果等价） |
| 字面与教学脚本完全同构 | **不要求**；属风格差，非功能缺口 |

**结论：本算例下生成器无功能缺口；无需为对齐字面去改正代码。**

---

## 6. 相关文件路径（绝对路径）

### 本机复核目录

- 算例目录：`examples/eigen_column/`（及同目录对照 Tcl）
- `run_model.tcl`（手写）
- `generator_eigen.tcl`（生成器风格导出）
- `generator_eigen.params.json`
- 本文件
- 本轮跑出：`eigen_values_hand.out`、`eigen_values.out`

### OpenSees 可执行文件

- OpenSees 3.8.0（`GEO2D_OPENSEES_EXE` 或常规安装路径）

### 仓内生成器逻辑（只读，未改）

- `src/Geo2D.App/Services/Tcl/TclEigenModalWriter.cs`
- `src/Geo2D.App/Services/Tcl/TclMixedDof.cs`（`ConstraintsLine` → Plain / Transformation）

---

## 总判

**物理等价；关键数字（三阶 λ/f）在本机 OpenSees 3.8.0 下 Δλ~1e-12 一致；生成器对本题无功能缺口；字面差仅为展开写法 / Plain vs Transformation / 是否 `-fullGenLapack`。未改生成器、未 push。**
