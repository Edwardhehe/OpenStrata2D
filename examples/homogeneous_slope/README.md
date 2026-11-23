# 均质边坡强度折减（SRM）算例

对齐 MIDAS GTS NX **Slope Stability (SRM)**：

- 折减：`c_f = c/SRF`，`φ_f = arctan(tanφ/SRF)`，ψ 同步；全部土体层同时折减。
- 安全系数 = 最后一次收敛的 SRF（GTS：Strength Reduction Factor → Factor of Safety）。
- 本算例为独立分析工况（`analysis_mode=srm`），非施工阶段末应力继承。

## 几何与材料

- 坡高 H = 10 m，坡角 45°（坡面从 (20,0) 到 (30,10)）。
- 地基向下延伸 10 m；左右侧向约束水平位移，底边固定。
- Mohr-Coulomb：γ = 20 kN/m³（ρ=2000），c = 12.38 kPa，φ = 20°，ψ = 0，E = 100 MPa，ν = 0.3。
- 文献量级：Dawson / Griffiths 类均质 45° 边坡 FoS ≈ **1.0**。
- 本仓库 	ests/verify_srm.py 粗网格实测 **Fs ≈ 0.95**（resolution=0.05；加密网格/提高精度会略有变化）。

## 运行

GUI：分析页勾选「边坡稳定 (SRM)」，设初始 Fs=0.8、增量 0.1、精度 0.05、上限 1.6，求解。

或脚本：

```
analysis srm
srm initial=0.8 increment=0.1 resolution=0.05 max=1.6
```

命令行 verify：

```
python tests/verify_srm.py
```

## 与 GTS 差异（第一期）

| 项 | GTS NX | Geo2D v1 |
|----|--------|----------|
| 折减对象 | c、tanφ、剪胀角；各层同步 | 同左（MC） |
| 收敛判据 | 非线性平衡不收敛 | OpenSees 不收敛 + 过大位移软判据 |
| 增量 | 固定增量或 Arc-Length | 固定增量 + 二分到 resolution |
| 施工阶段衔接 | 可勾选阶段末应力做 SRM | 独立工况（重力平衡各试算重建） |
| SAM / 三维 | 有 | 未做 |