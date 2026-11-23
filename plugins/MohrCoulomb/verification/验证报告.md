# Geo2D MohrCoulomb 本构验证报告

- **时间**: 2026-11-02（Asia/Shanghai）
- **仓库**: 本仓库根目录
- **本构位置**: `plugins/MohrCoulomb/`
- **验证套件**: `plugins/MohrCoulomb/verification/`
- **约束**: 本地落盘；**未** `git commit` / **未** `push`

---

## 1. 目的

对 Geo2D 自研平面应变 Mohr–Coulomb（真六棱锥 + Clausen 风格 face/edge/apex 回映）做务实可跑完的本构核对：

1. 材料点：弹性段、单轴压缩 \(q_u\)、真三轴 CD 峰值、平面应变材料点 CD、纯剪；
2. \(\psi=0\) 与 \(\psi=\varphi\) 剪胀对比（定性/定量尝试）；
3. 单单元平面应变 FE CD（复用/迁入 `_mc_bench`）；
4. 理论 vs 数值对比表与偏差说明。

---

## 2. 实现与路径

| 角色 | 路径 |
|------|------|
| 回映核心 | `plugins/MohrCoulomb/cpp/MohrCoulomb_core.c` / `.h` |
| OpenSees 材料壳 | `plugins/MohrCoulomb/cpp/MohrCoulomb_mat.c`（`OPS_PLANESTRAIN_TYPE`） |
| DLL | `plugins/MohrCoulomb/build/windows/MohrCoulomb.dll`；`artifacts/solvers/MohrCoulomb.dll` |
| 验证驱动 | `verification/drivers/mc_mp_suite.c`、`verification/drivers/ps_fe_cd.tcl` |
| 脚本 | `verification/scripts/run_mp_suite.ps1`、`run_ps_fe_cd.ps1`、`plot_verification.py` |
| 新跑结果 | `verification/results/mp/`、`verification/results/fe/` |
| 图 | `verification/figures/` |
| Desktop 旧跑迁入 | `verification/results/from_desktop_mc_bench/`（见其中 `SOURCE.txt`） |

Tcl 约定：`nDMaterial MohrCoulomb $tag $c $phiDeg $psiDeg $E $nu $rho`（应力单位 Pa，角度 deg）。

屈服函数（拉正）：

\[
f=\tfrac12(\sigma_1-\sigma_3)+\tfrac12(\sigma_1+\sigma_3)\sin\varphi - c\cos\varphi
\]

---

## 3. 统一参数

| 参数 | 值 |
|------|-----|
| \(c\) | 20 kPa |
| \(\varphi\) | 30° |
| \(\psi\) | 0°（剪胀对比另含 30°） |
| \(E\) | 30 MPa |
| \(\nu\) | 0.3 |
| 真三轴 / PS CD 围压 \(\sigma_3\) | 100 kPa（压正） |
| 纯剪围压 \(p_0\) | 100 kPa |

理论峰值（压正岩土约定）：

| 公式 | 值 |
|------|-----|
| \(q_u=2c\cos\varphi/(1-\sin\varphi)\) | **69.282032 kPa** |
| \(q_f=q_u+2\sigma_3\sin\varphi/(1-\sin\varphi)\) | **269.282032 kPa** |
| 纯剪 \(\tau_y=c\cos\varphi+p_0\sin\varphi\) | **67.320508 kPa** |

---

## 4. 结果对比表

### 4.1 材料点（`mc_mp_suite`，链接同一 `MohrCoulomb_core`）

| 算例 | 理论 (kPa) | 数值 (kPa) | 相对偏差 | 说明 |
|------|------------|------------|----------|------|
| 弹性平面应变 Hooke | — | max‖Δσ‖=0 | **PASS** | `elastic_ps.csv` |
| 单轴压缩 \(q_u\) | 69.282032 | 69.282032 | **≈0.000%** | 逼近屈服面；刚过屈服嵌套停步 |
| 真三轴 CD \(q_f\) | 269.282032 | 269.282032 | **≈0.000%** | \(\sigma_2=\sigma_3\) 棱边路径 |
| 平面应变 MP CD \(q_f\) | 269.282032 | 269.282032 | **≈0.000%** | `mc_elastic_increment` + 回映 |
| 纯剪 \(\tau_y\) | 67.320508 | 67.315385 | **−0.0076%** | 屈服前峰值；见下「回映尖点」 |

### 4.2 单单元 PS-FE CD（OpenSees 3.8.0 + `MohrCoulomb.dll`）

| 量 | 理论 | 数值 | 相对偏差 |
|----|------|------|----------|
| 峰值 \(q=\sigma_1-\sigma_3\) | 269.282 kPa | **268.681 kPa** | **−0.223%** |
| 围压 \(\sigma_3\) | 100 kPa | 100.000 kPa | ~0 |

来源：本次 `verification/logs/ps_fe_cd.log` / `results/fe/ps_fe_cd_curve.csv`；与 Desktop `_mc_bench` 的 `REPORT_mc_bench.md`（run4）一致。

说明：理想塑性 + 工程上塑性切线暂用弹性切线，刚达屈服后全局 Newton 易不收敛而停步；停步应力贴面（\(f\sim O(10^2)\) Pa 相对 \(10^5\) 可忽略），偏差主要来自停步而非强度准则公式错误。

### 4.3 剪胀 \(\psi=0\) vs \(\psi=\varphi\)

| 尝试 | 结果 |
|------|------|
| 屈服后面回映 / 应变驱动体变 | **无法区分** \(\psi\) |
| 一维压缩侧向应力 | 该弹性路径对 \(\varphi=30^\circ,\nu=0.3\) **不屈服**（K0 路径在面内） |

**原因（验证发现）**：一旦 \(f>0\)，`return_prin` 中「Crossed apex?」判断

`if (s1 <= apex && s3 <= apex)`（`MohrCoulomb_core.c` 约 L168）

在压应力区几乎恒真，回映被误送到抗拉尖点 \(\sigma=c\cot\varphi\approx34.641\) kPa（拉正）。纯剪 CSV 在 \(\tau\) 刚过理论峰值后 \(\tau\to0\)、应力跳到尖点，可复现。

因此：

- **峰值强度**核对仍有效（弹性逼近屈服面 / FE 停在贴面状态）；
- **塑性流动与剪胀角**目前不能用连续塑性段做定量对比；属实现问题，记入未覆盖/待修。

---

## 5. 图

| 图 | 文件 |
|----|------|
| 单轴曲线 | `figures/uniaxial_ss.png` |
| 真三轴 MP | `figures/triax_cd_q.png` |
| 平面应变 MP | `figures/ps_mp_cd_q.png` |
| 纯剪 | `figures/pure_shear.png` |
| 峰值柱状对比 | `figures/peak_compare_bar.png` |
| PS-FE CD | `figures/ps_fe_cd_q.png` |
| Desktop 迁入图 | `results/from_desktop_mc_bench/*.png` |

---

## 6. 复现

```powershell
# 材料点套件
.\plugins\MohrCoulomb\verification\scripts\run_mp_suite.ps1

# 单单元 FE（脚本将 Tcl 放到 artifacts/solvers 下以 ASCII 路径调用 OpenSees）
.\plugins\MohrCoulomb\verification\scripts\run_ps_fe_cd.ps1

# 出图（需 matplotlib）
python .\plugins\MohrCoulomb\verification\scripts\plot_verification.py
```

---

## 7. 结论

1. **强度准则 / 弹性段**：与经典 MC 公式一致。材料点峰值偏差 ≈0%；单单元 PS-FE CD 峰值偏差 **−0.223%**，可接受并由理想塑性牛顿停步解释。
2. **DLL 仅 PlaneStrain**：不能经 stdBrick/SSPbrick 做真三轴 FE；真三轴靠同一 core 的材料点路径核对（见 Desktop 迁入 `REPORT_mc_triax.md`）。
3. **剪胀 \(\psi\)**：因回映尖点误判，塑性段流动未能完成 \(\psi=0\)/\(\psi=\varphi\) 对比；**建议修复 apex 穿越条件（参照 Clausen 符号约定）后再补剪胀定量验证**。
4. **未覆盖**：硬化/软化、循环加卸载、多单元边值、关联塑性一致切线、三维 nDMaterial 扩展。

---

## 8. 目录结构（verification）

```
verification/
  REPORT.md                 # 本报告
  drivers/                  # mc_mp_suite.c, ps_fe_cd.tcl
  scripts/                  # run_*.ps1, plot_verification.py
  results/mp/               # 材料点 CSV
  results/fe/               # FE CSV
  results/from_desktop_mc_bench/  # 旧跑迁入 + SOURCE.txt
  figures/                  # 图
  logs/                     # mp_suite.log, ps_fe_cd.log
  build/                    # 本地编译产物（可不入库）
```
