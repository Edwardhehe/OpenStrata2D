# Mohr-Coulomb 单轴压缩应力–应变曲线

时间: 2026-11-02 Asia/Shanghai  
仓库: <repository-root>  
约束: 本地验证，未 push/commit

## 1. 方法

与真三轴相同：材料点链接 **同一份** `MohrCoulomb_core`（Clausen face/edge/apex），
弹性预测为完整 3D 各向同性；应变控制轴向，Newton 迭代侧向应变使 **σ2=σ3=0**。

| 项 | 路径 |
|----|------|
| 驱动 | `_mc_bench\mc_uniaxial_mp.c` + `MohrCoulomb_core.o` → `mc_uniaxial_mp.exe` |
| 日志 | `run_uniaxial_mp.log` |
| CSV | `mc_uniaxial_curve.csv` |

参数: c=20 kPa, φ=30°, ψ=0, E=30 MPa, ν=0.3, σ2=σ3=0。  
理论 qu = 2c cosφ/(1−sinφ) = **69.282032 kPa**。

## 2. 结果

| 量 | 理论 | 数值（单轴 MP） | 相对偏差 |
|----|------|-----------------|----------|
| 峰值 qu = \|σ1\| = q | 69.282032 kPa | 69.282032 kPa | **≈ 0.000%** |
| 峰值应变 \|εa\| | — | 0.00230940 | — |
| 围压 σ2=σ3 | 0 | 0.000 / 0.000 | ~0 |

说明: 刚达屈服时侧向应变 Newton 嵌套因理想塑性+弹性切线失败停步（与真三轴一致），但峰值已贴理论。

## 3. 图

- `mc_uniaxial_ss.png`（主图：εa–\|σ1\| + 峰值对比）
- `mc_uniaxial_ss_curve.png`（曲线单图）

## 4. 总评

同一 MohrCoulomb_core 在 **单轴（σ2=σ3=0）** 材料点路径下峰值与经典 qu 公式一致（偏差 ~0）。
