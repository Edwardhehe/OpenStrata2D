# Geo2D HardeningSoil（HS）本构验证报告

- **时间**: 2026-11-02（Asia/Shanghai）
- **仓库**: 本仓库根目录
- **本构位置**: `plugins/HardeningSoil/`
- **验证套件**: `plugins/HardeningSoil/verification/`
- **约束**: 本地落盘；**未** `git commit` / **未** `push`

---

## 1. 目的

对齐 MohrCoulomb `plugins/MohrCoulomb/verification/` 做法，对 Geo2D 外接 HardeningSoil（numgeo HS-MN-Bricks）做可跑完的本构核对：

1. 实现定位：DLL、Tcl 写出、小应变开关 \(G_0/\gamma_{0.7}\)、界面 kPa vs 内部 Pa；
2. 弹性/卸载段（oedometer \(m=0\) → \(M_{ur}\)）；
3. 排水三轴 CTC 峰值 \(q_f\)（相对 MC / 双曲线）；
4. **HS-Small / 剪胀 \(\psi\) / OCR / 循环滞回**定量趋势（本轮补齐）；
5. 复用 `examples/hs_paper_validation`、`examples/hs_oedometer`、`tests/tcl_theory_e2e/hs_*` 与 C# 单测；
6. 明确符合 / 偏差 / 未覆盖（或 SKIP/N/A）项。

---

## 2. 实现与路径

| 角色 | 路径 |
|------|------|
| Fortran 核（上游） | `plugins/HardeningSoil/vendor/numgeo-hs-bricks/`（BSD-3；Matsuoka–Nakai + BRICK 小应变） |
| C ABI | `fortran/hs_c_api.f90`、`cpp/hs_c_api.h`、`cpp/hs_driver_api.*` |
| OpenSees C nDMaterial | `cpp/HardeningSoil_mat.c`（`OPS_PLANESTRAIN_TYPE`） |
| DLL | `plugins/HardeningSoil/build/windows/HardeningSoil.dll`；`artifacts/solvers/HardeningSoil.dll` |
| 版本串 | `HardeningSoil/0.3.0-opensees-ndmaterial (numgeo HS-MN-Bricks)` |
| 验证脚本 | `verification/scripts/run_paper_validation.ps1`、`run_oedometer.ps1`、`collect_e2e.ps1`、`run_csharp_hs_tests.ps1`、`run_full_extra.ps1`、`plot_verification.py`、`run_all.ps1` |
| 额外驱动 | `verification/drivers/hs_extra_suite.py` |
| 结果 | `verification/results/{paper,oedometer,e2e_*,csharp_tests,extra}/` |
| 图 | `verification/figures/` |

### 2.1 Tcl / 参数约定

```tcl
nDMaterial HardeningSoil $tag E50 Eoed Eur m c phi psi nu pref K0nc Rf Ei alpha Hpp gamma07 G0 [rho [sxx syy s33 sxy]]
```

- **始终 16 参**（`nprops=16`）。`alpha`/`Hpp` 为 0 时 DLL 内校准一次。
- **Geo2D 工程 / C# Writer**：应力与模量单位为 **Pa**。
- **论文复现 FE / ctypes 脚本**可用 **kPa 自洽单位制**；与 Pa 路径不混用即可。

### 2.2 小应变开关 \(G_0 / \gamma_{0.7}\)

| `useSmallStrain` | 行为 |
|------------------|------|
| **false（默认）** | `G0 = Gur_ref = Eur/(2(1+ν))`，退化为普通 HS；**禁止** `G0=0` |
| **true** | 用户 `G0`、`gamma07`；要求 `G0 > Gur_ref` 且 `gamma07 > 0` |

本轮 ctypes 简单剪切：`G0=3·Gur`、`γ0.7=1e-4` vs 关闭路径，并做 `γ0.7×10` 敏感性。

### 2.3 与 PLAXIS / 上游一致性

`docs/本构一致性.md`：**屈服/硬化/流动未在本仓改写**；破坏面为 **Matsuoka–Nakai**。外壳：平面应变、符号桥、小应变默认关闭、K0 初应力包装。

---

## 3. 摘要表（新旧全部）

数据：`results/peak_summary.csv`（既有）+ `results/full_summary.csv`（本轮额外）。

### 3.1 既有算例

| 算例 | 驱动 | 关键量 | 理论 | 数值 | 相对偏差 | 结论 |
|------|------|--------|------|------|----------|------|
| Schanz1999 oedometer \(m=0\) | OpenSees.exe + nDMaterial | 卸载割线 vs \(M_{ur}\) | 66666.7 | 66666.7 | **~0%** | **PASS** |
| Schanz1999 oedometer \(m=0.65\) | 同上 | 卸载 vs \(M_{ur}(\sigma_{mid})\) | 58462.7 | 44826.5 | **23.3%** | **PARTIAL** |
| Schanz1999 CD \(\sigma_3=300\) | ctypes `HS_Create(ntens=6)` | \(q_f\) vs MC | 761.52 | 762.53 | **0.13%** | **PASS** |
| Benz dense CD \(\sigma_3=300\) | 同上 | \(q_f\) vs MC | 1213.85 | 1238.71 | **2.05%** | **PASS** |
| hs_oedometer A/B \(m=0\) | OpenSees nD | 卸载/再加载 vs \(M_{ur}\) | 100000 | 100000 | **~0%** | **PASS** |
| hs_oedometer D \(m=0.5\) | 同上 | 卸载 vs \(M_{ur,mid}\) | 93622.9 | 79506.4 | **15.1%** | **PARTIAL** |
| C# `HardeningSoilMaterialTests` | `dotnet test` | — | 10 | 10 | 0 | **PASS** |
| C# HS emit / DbRoundTrip | `dotnet test` | — | 9 | 9 | 0 | **PASS** |
| `hs_static` / `hs_staged` e2e | Tcl Writer + OS | K0 竖向平衡 | — | 已收录 | — | **既有通过** |

### 3.2 本轮补齐（2026-11-02）

| 算例 | 驱动 | 判据 | 关键数值 | 结论 |
|------|------|------|----------|------|
| HS-Small \(G0/\gamma_{0.7}\) | ctypes 简单剪切 | \(G_\mathrm{on}/G_\mathrm{off}\ge1.5\)；ON 随 \(\gamma\) 衰减；更大 \(\gamma_{0.7}\) 同应变下更硬 | 比值 **1.78**；\(G_\mathrm{end}/G_\mathrm{on,first}\approx0.20\)；\(\gamma=10^{-3}\) 时 \(G(\gamma_{0.7}\times10)/G(\gamma_{0.7})\approx1.88\) | **PASS** |
| 剪胀 \(\psi=0\) vs \(16^\circ\) | ctypes CTC \(\sigma_3=300\) | \(\varepsilon_v(\psi=16)<\varepsilon_v(\psi=0)\) @ 5%（压缩为正 → 更剪胀） | \(\Delta\varepsilon_v=\) **-0.0179**；末段 \(d\varepsilon_v/d\varepsilon_1\)：0.019 vs **-0.757** | **PASS** |
| OCR=4 vs NC | ctypes 等向预压卸载再 CTC | \(E_\mathrm{oc}/E_\mathrm{nc}@0.1\%>1.2\)；\(q_\max\) 差 \<10% | 刚度比 **1.38**；\(q_\max\) 254.4 vs 254.3（~0%） | **PASS** |
| 循环加卸载 | ctypes CTC | \(E_\mathrm{ur}/E_\mathrm{primary}>1.5\)；\(E_\mathrm{ur}\) 在 \([0.3,3]E_\mathrm{ur}(\sigma_3)\) | 比值 **2.45**；\(E_\mathrm{ur,num}=84796\) vs \(E_\mathrm{ur,th}=84821\)（~0%） | **PASS** |
| OpenSees 单单元 FE CD | OpenSees.exe quad PS | 恒 \(\sigma_3\) 排水 CTC | — | **SKIP**（根因见 §4.2） |
| `cantilever_mat_compare/hs` | Geo2D GUI `build.txt` | 同网开挖位移 | — | **SKIP**（无 headless Tcl） |
| 渗流 / QuadUP | — | — | — | **N/A**（文档不支持） |
| 梁桩混用 | — | — | — | **N/A**（文档不支持） |

判据（论文 CTC）：`err_qf < 5%`，`err_E50 < 25%`，曲线点 1%/2%/5% 相对误差 \<30%。

---

## 4. 详细说明

### 4.1 弹性 / 卸载核（符合）

- \(m=0\) 侧限卸载/再加载割线与 \(M_{ur}\) 一致（~0 误差）。
- 循环卸载割线与 \(E_\mathrm{ur}(\sigma_3)\) 几乎重合（本轮 **~0%**），进一步证实 Eur 核。

### 4.2 排水三轴峰值与 FE CD（符合 / SKIP）

- Hostun loose / dense CTC \(q_f\)：**PASS**（ctypes 同源核）。
- **OpenSees 单单元 FE CD = SKIP**：PlaneStrain 单 quad 难以伺服恒 \(\sigma_3\)；材料 IC + 轴向 SP 实为约束压缩而非 CTC；历史 probe 显示 `revertToStart` 清空初应力、静水路径触及强度上限。**替代**：ctypes `HS_*` `ntens=6` CTC（`examples/hs_paper_validation/triaxial_ctypes_cd.py` + 本套件）。Oedometer / e2e 已覆盖 OpenSees.exe nD 封装。

### 4.3 \(m>0\) oedometer（PARTIAL）

- 卸载/virgin 与理想 \(M_{ur}(\sigma)\)、\(E_\mathrm{oed}(\sigma)\) 偏差 15–30% 量级；\(m=0\) 已证 Mur 核正确。

### 4.4 小应变段（本轮 PASS）

- 关闭路径：\(G_\mathrm{tang0}\approx G_\mathrm{ur}\)。
- 开启 \(G0=3G_\mathrm{ur}\)：初割线刚度显著高于关闭（比值 1.78）；随剪应变衰减；\(\gamma_{0.7}\) 放大 10 倍后同应变刚度更高。
- **说明**：仓内无数字化 Benz HS-Small 试验曲线；结论为相对 HD / Benz-like \(G=0.7G0@\gamma_{0.7}\) 公式的**趋势 + 开关敏感性** PASS，非逐点试验复现。

### 4.5 剪胀 / OCR / 循环（本轮 PASS）

- \(\psi=16^\circ\) 相对 \(\psi=0\)：体积应变更剪胀（压缩为正时 \(\varepsilon_v\) 更小），侧向扩展更大。
- OCR=4：小应变割线更硬，峰值强度与 NC 几乎相同（屈服面未改）。
- 循环：卸载段刚度显著高于主加载，且对齐 \(E_\mathrm{ur}(\sigma_3)\)。

### 4.6 工程 Tcl e2e（既有通过）

- Writer + K0 IC + 竖向平衡；非完整本构曲线族。

---

## 5. 符合 / 偏差 / 未覆盖

### 符合

- DLL / HS_* ABI；关闭小应变退化；\(m=0\) Mur；CTC \(q_f\)；HS-Small 开关与 \(\gamma_{0.7}\) 敏感性趋势；\(\psi\) 剪胀方向；OCR 初刚度；循环 Eur 段；UI kPa→Pa；e2e K0。

### 偏差（已知 PARTIAL）

- \(m>0\) oedometer 15–30%；CTC \(E_{50}\) 相对双曲线 ~12–18%。

### 仍 SKIP / N/A

| 项 | 状态 | 原因 |
|----|------|------|
| OpenSees 单单元 FE 排水 CTC | SKIP | 见 §4.2；ctypes CTC 替代 |
| 同网开挖位移对标（cantilever hs） | SKIP | 仅有 GUI `build.txt`，无批处理 Tcl |
| 渗流耦合 / QuadUP | N/A | `OPENSEES_NDMATERIAL.md` 明确不支持 |
| 梁 / 桁架 / 桩混用 | N/A | 同上 |
| Benz HS-Small **试验曲线逐点**对标 | 未做（趋势已 PASS） | 仓内无 digitized 参考曲线；若 Leo 提供可再加 |

---

## 6. 图与结果路径

| 内容 | 路径 |
|------|------|
| 峰值/误差柱状图 | `figures/peak_compare_bar.png` |
| Schanz oedometer / CTC | `figures/oedometer_*.png`、`triaxial_*.png` |
| HS-Small G 衰减 | `figures/small_strain_G_decay.png` |
| 剪胀 \(\psi\) | `figures/psi_dilatancy.png` |
| OCR vs NC | `figures/ocr_vs_nc.png` |
| 循环滞回 | `figures/cyclic_hysteresis.png` |
| 既有汇总 | `results/peak_summary.csv` |
| 本轮汇总 | `results/full_summary.csv`、`results/extra/*` |
| 日志 | `logs/full_extra.log`、`logs/fe_cd_attempt.log` 等 |

---

## 7. 如何复跑（本地）

```powershell
cd <Geo2D根>
.\plugins\HardeningSoil\verification\scripts\run_paper_validation.ps1
.\plugins\HardeningSoil\verification\scripts\run_oedometer.ps1
.\plugins\HardeningSoil\verification\scripts\collect_e2e.ps1
.\plugins\HardeningSoil\verification\scripts\run_csharp_hs_tests.ps1
.\plugins\HardeningSoil\verification\scripts\run_full_extra.ps1
.\.venv\Scripts\python.exe .\plugins\HardeningSoil\verification\scripts\plot_verification.py
# 或一键：
.\plugins\HardeningSoil\verification\scripts\run_all.ps1
```

依赖：`artifacts/solvers/OpenSees.exe`、`plugins/HardeningSoil/build/windows/HardeningSoil.dll`、MSYS2 ucrt64 运行时。

---

## 8. Git 状态

- 本次写入：`plugins/HardeningSoil/verification/**`（drivers/scripts/results/figures/logs/报告）
- **未**执行 `git commit` / **未** `push`
- 本构物理 / 屈服硬化：**未改**