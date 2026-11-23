# eigen_column_min — 平面应变土柱特征值最小回归

- 几何：宽 2 m × 高 10 m；网格 nx=1, ny=8
- 材料：ElasticIsotropic E=30 MPa, ν=0.3, ρ=1800
- 边界：底固定；左右仅 ux=0
- 单元：`enhancedQuad` PlaneStrain（一致质量，对齐 Geo2D 模态默认）
- 求解：`eigen -fullGenLapack 3`
- 理论金样：侧限杆 f1 = c/(4H)，c=√(Eoed/ρ)，Eoed=E(1-ν)/((1+ν)(1-2ν)) → **f1 ≈ 3.7447 Hz**
- 本机 OpenSees 3.8：F1_FEM ≈ 3.7507 Hz，相对误差 ≈ **0.16%** → PASS

运行：
```
OpenSees.exe run_model.tcl
```
期待输出含 `VERDICT=PASS_eigen_column_min`。
