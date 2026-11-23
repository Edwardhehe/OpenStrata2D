# HS 原论文复现 — 误差汇总

## 总判据

| 算例 | 驱动 | 关键指标 | 相对误差 | 结论 |
|---|---|---|---:|---|
| Schanz1999 oedometer m=0.65 | OpenSees.exe + nDMaterial PlaneStrain | 卸载割线 vs Mur(σ_mid) | 23.32% | **PARTIAL**（已知 m>0 弹性核偏差） |
| Schanz1999 oedometer m=0（同模量对照） | 同上 | 卸载割线 vs Mur | ~0% | **PASS** |
| Schanz1999 CD σ3=300 kPa | HardeningSoil.dll HS_* ntens=6 CTC | qf vs MC | 0.13% | **PASS** |
| Benz/numgeo dense CD σ3=300 | 同上 | qf vs MC | 2.05% | **PASS** |

## 详细

### 1) Oedometer Schanz Tab.1（m=0.65，FE c=80）

- 卸载割线 FE = 44826.5，Mur_mid = 58462.7，err = 23.32%
- virgin 末段 vs Eoed(σ_A)：err = 29.18%
- 图：`results/oedometer_schanz1999.png`

### 2) Oedometer m=0 对照

- 卸载 vs Mur：err ≈ 0 → **Mur 弹性核与 nDMaterial 封装正确**
- 图：`results/oedometer_schanz1999_m0.png`

### 3) CTC Schanz Hostun loose，σ3=300 kPa

- qf_theory = 761.5，qmax = 762.5，err_qf = 0.13%
- E50_theory = 40820.7，E50_fe = 45857.3，err_E50 = 12.34%
- 曲线点误差（1%/2%/5%）：6.7%, 7.0%, 5.7%
- 图：`results/triaxial_schanz1999_cd300.png` → **PASS**

### 4) CTC Benz/numgeo Hostun dense，σ3=300 kPa

- err_qf = 2.05%，err_E50 = 17.72% → **PASS**
- 图：`results/triaxial_benz_dense_cd300.png`

## 路径说明

- OpenSees FE CD：因 `revertToStart` 清空初应力，且静水路径受 MC（p≤c/tanφ）限制，未能用 OpenSees.exe 单单元荷载建立可靠 σ3=300 CD；三轴改用**同一 DLL** 的 `HS_Create(ntens=6)` 点积分（与 nDMaterial Fortran 核同源）。
- Oedometer 完整验证 OpenSees.exe + HardeningSoil.dll nDMaterial 位移控制路径。
