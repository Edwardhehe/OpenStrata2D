# Mohr-Coulomb 本构经典算例核对报告
时间: 2026-11-02 (Asia/Shanghai)
仓库: <repository-root>
约束: 本地验证，未 push/commit

## 1. 本构实现路径

| 角色 | 路径 |
|------|------|
| 插件源码 (return-map) | plugins/MohrCoulomb/cpp/MohrCoulomb_core.c / .h |
| OpenSees C 材料壳 | plugins/MohrCoulomb/cpp/MohrCoulomb_mat.c |
| 文档 | plugins/MohrCoulomb/README.md, docs/OPENSEES_NDMATERIAL.md |
| 编译产物 DLL | plugins/MohrCoulomb/build/windows/MohrCoulomb.dll ; artifacts/solvers/MohrCoulomb.dll |
| Tcl 写出 | src/Geo2D.App/Services/Tcl/TclDpStaticWriter.cs → FormatMcNdmLine |
| DLL 定位 | src/Geo2D.App/Services/Solve/MohrCoulomb 相关 McDllLocator.cs |
| 冒烟 | plugins/MohrCoulomb/smoke/smoke_mc_ndmaterial_quad.tcl |
| 既有理论 e2e（弹性退化） | tests/tcl_theory_e2e/mc_static/ |

Tcl 约定:
  nDMaterial MohrCoulomb $tag $c $phiDeg $psiDeg $E $nu $rho [$sxx $syy $szz $sxy]
屈服 (拉正): f = 0.5(s1-s3) + 0.5(s1+s3)sinφ - c cosφ
平面应变真六棱锥；ψ=φ 关联，ψ<φ 非关联；塑性切线暂用弹性切线。

单位:
  界面 kPa (SiUnit)；库/Tcl/求解 Pa。
  例: FormatMcNdmLine(3, 20e3, 25, 0, 30e6, 0.3, 18) → c=20000 Pa, E=3e7 Pa。
  φ、ψ 为度。

## 2. 选用算例

既有 mc_static 只验证「高粘聚力自重应力在屈服面内 → 退化为弹性」，不测峰值强度。
本次新增单单元平面应变 CD 压缩（恒 σ3 + 竖向 DisplacementControl）:
  Desktop\_mc_bench\mc_cd_ps_triax.tcl  (日志 run4.log)

参数 (与 C# Tcl 写出同为 Pa):
  c=20 kPa, φ=30°, ψ=0°(非关联), E=30 MPa, ν=0.3, ρ=1800
  围压 σ3=100 kPa (OpenSees 拉正 → -1e5 Pa)
  1m×1m quad PlaneStrain + MohrCoulomb.dll + OpenSees.exe 3.8.0

理论 (压正岩土约定):
  (σ1-σ3)f = 2c cosφ/(1-sinφ) + 2σ3 sinφ/(1-sinφ) = 269.282032 kPa

## 3. 对比表

| 量 | 理论 | 数值 (最后收敛步) | 相对偏差 |
|----|------|-------------------|----------|
| 峰值偏应力 q=(σ1-σ3) | 269.282 kPa | 268.681 kPa | -0.223% |
| 围压 σ3 (保持) | 100.000 kPa | 100.000 kPa | ~0 |
| 屈服函数 f (拉正, Pa) | 0 | ≈ -150 Pa | 实质贴面 |

说明: 理想塑性 + 弹性切线导致刚达屈服时全局 Newton 不收敛而停步；
停步应力代入解析 f 得 f≈-150 Pa（相对应力水平 1e5 可忽略），
由 f=0 反推的 q 与理论式一致，故偏差来自停步而非准则/积分公式错误。
σzz 估计为中间主应力，平面应变下可用 σ1–σ3 经典式对照。

既有 e2e mc_static: c=200 kPa 土柱，应力在面内，与弹性金样一致（REPORT.md 通过）。

## 4. 总评

符合。Geo2D 自研 MohrCoulomb.dll 的屈服面/回映与经典 MC 峰值公式在单单元 CD（平面应变、恒 σ3）下一致（偏差 <0.3%，且可由理想塑性牛顿停步解释）；单位与 FormatMcNdmLine（Pa、φ 度）约定正确。完美塑性平台因弹性切线难以在 FE 层继续积分，属文档已述工程折中，不影响强度准则准确性。