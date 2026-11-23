# Hardening Soil 一维侧限压缩：理论 vs FEM

求解：`OpenSees.exe` + `HardeningSoil.dll`（Tcl `nDMaterial HardeningSoil`，非 OpenSeesPy）。
网格：单层 1×1 m `quad` PlaneStrain；侧面 ux=0，底固定，顶位移控制（压缩为正应变）。
小应变：关闭（`G0 = Eur/(2(1+ν))`）。排水、准静态。

## 理论要点

- 主加载侧限模量：`Eoed(σ) = Eoed_ref · ((c cosφ + σ sinφ)/(c cosφ + pref sinφ))^m`
- 卸载/再加载：先由 Eur、ν 得弹性侧限模量 `Mur = Eur(1-ν)/((1+ν)(1-2ν))`，再乘同一应力因子。
- 注意：HS 从近零应力启动时，初段接近弹性核（~Mur），随后塑性发展、割线向 Eoed 靠近；故 virgin 对照取**末段割线**，UR 对照取整段卸载割线。

## 算例 A/B/C（m=0）

| 量 | 理论 | FEM | 相对误差 |
|---|---:|---:|---:|
| 卸载割线 vs Mur | 100000.0 | 100000.0 | 0.00% |
| 再加载割线 vs Mur | 100000.0 | 100000.0 | 0.00% |
| virgin 末段 vs Eoed | 30000.0 | 42793.6 | 42.65% |
| 卸载末 σ_v | 30.62 | 30.62 | 0.00% |

参数：Eoed=30000，Eur=90000，ν=0.2 → Mur=100000.0 kPa；c=80 kPa（提高以避开剪切破坏平台）。

![case_AB](case_AB.png)

## 算例 D（m=0.5）

| 量 | 理论 | FEM | 相对误差 |
|---|---:|---:|---:|
| 卸载割线 vs Mur(σ_mid) | 93622.9 | 79506.4 | 15.08% |
| virgin 末段 vs Eoed(σ_A) | 30712.6 | 40575.0 | 32.11% |
| 卸载末 σ_v | 19.88 | 33.55 | 68.71% |
| Mur/Eoed @ σ_A | 3.333 | — | — |

![case_D](case_D.png)

## 偏差来源（简短）

1. **弹性核 + 硬化**：主加载初段偏硬（近 Mur），末段才接近 Eoed；纯 Eoed 积分曲线偏软。
2. **eleResponse 应力不可靠**：本算例用底边反力求和得 σ_v（与单元应力读数脱钩）。
3. **K0 初应力**：当前插件在 `revertToStart` 时会清掉 commit 应力，故算例从零应力位移控制启动，并用较高 c 避免过早剪切破坏。
4. **卸载刚度**：FEM 卸载/再加载割线与 Mur（非裸 Eur）一致，说明侧限弹性换算正确。

## 复跑

```powershell
cd <Geo2D根>
.\.venv\Scripts\python.exe examples\hs_oedometer\run.py
```

产出：`out/case_*.tcl|csv|log`，`results/theory_vs_fe.md|compare.json|*.png`。
