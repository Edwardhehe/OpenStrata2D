# Mohr-Coulomb 真三轴压缩复核（补充平面应变 CD）
时间: 2026-11-02 Asia/Shanghai
仓库: <repository-root>
约束: 本地验证，未 push/commit

## 1. 能否 OpenSees 真三轴 FE？

**不能。** `MohrCoulomb.dll` / `MohrCoulomb_mat.c` 显式：
- `thisObj->matType = OPS_PLANESTRAIN_TYPE`（PlaneStrain）
- 应变接口 3 分量 `[exx,eyy,gxy]`，`εzz=0`；弹性增量 `mc_elastic_increment` 亦按平面应变
- 横幅: `MohrCoulomb nDMaterial (Geo2D) — PlaneStrain C plugin`

试跑（Desktop\_mc_bench）:
| Tcl | 单元 | 结果 |
|-----|------|------|
| mc_triax_brick_attempt.tcl | stdBrick | `WrapperNDMaterial::getCopy - unknown code type: ThreeDimensional` |
| mc_triax_sspbrick_attempt.tcl | SSPbrick | 同上，材料指针分配失败 |

无 3D / Axisymmetric 材料类型时，axisymmetric 单元同样不可用。

## 2. 最接近的真三轴路径

材料点（MP）轴对称 CD：与 DLL **同一份** `MohrCoulomb_core`（Clausen face/edge/apex 回映）链接；
弹性预测改为完整 3D 各向同性；应变控制轴向，迭代侧向应变使 **σ2=σ3=σ3,held**。
真三轴落在六棱锥 **棱边**（σ2=σ3），与平面应变面内回映路径不同。

| 项 | 路径 |
|----|------|
| 驱动 | `_mc_bench\mc_triax_mp.c` + `MohrCoulomb_core.o` → `mc_triax_mp.exe` |
| 日志 | `run_triax_mp.log` |
| 曲线 CSV | `mc_triax_curve.csv` |

参数同前: c=20 kPa, φ=30°, ψ=0, E=30 MPa, ν=0.3, σ3=100 kPa。
理论 qf = 2c cosφ/(1-sinφ)+2σ3 sinφ/(1-sinφ) = **269.282032 kPa**。

## 3. 对比表

| 量 | 理论 | 数值（真三轴 MP） | 相对偏差 | 平面应变 FE（上次） |
|----|------|-------------------|----------|---------------------|
| 峰值 q=(σ1−σ3) | 269.282 kPa | 269.282029 kPa | **≈ 0.000%** | 268.681 kPa (−0.223%) |
| 围压 σ2=σ3 | 100 kPa | 100.000 / 100.000 | ~0 | σ3=100；σzz 为中间主应力 |
| 路径 | 轴对称棱边 | σxx=σzz 保持 | — | PlaneStrain 面回映 |

说明: MP 在刚达屈服时侧向应变 Newton 嵌套因理想塑性+弹性切线失败停步，但峰值已贴理论；PS-FE 停步偏差同因。

## 4. 图

- `mc_triax_q_vs_uy.png`
- `mc_triax_peak_bar.png`
- `mc_triax_compare_bar.png`

## 5. 总评

当前 MohrCoulomb **不能**经 OpenSees.exe+DLL 做 SSPbrick/stdBrick/轴对称真三轴 FE。
同一 return-map 核心在 **σ2=σ3** 材料点真三轴 CD 下峰值与经典公式一致（偏差 ~0）。
若产品需要 FE 真三轴，须扩展 nDMaterial 为 `OPS_THREEDIMENSIONAL_TYPE`（6 分量）或轴对称应变接口。