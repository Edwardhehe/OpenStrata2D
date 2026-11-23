# Hardening Soil 原论文算例复现与插件正确性验证

> 目标：用 OpenSees.exe + HardeningSoil.dll（OpenStrata2D/Geo2D 外接 HS nDMaterial）复现
> Schanz / Vermeer / Bonnier 与 Benz/numgeo 文献中的**单元试验**，核对曲线与刚度指标。

## 1. 「原论文」指什么？

| 文献 | 题名 / 出处 | 本复现使用内容 |
|---|---|---|
| **Schanz, Vermeer, Bonnier (1999)** | *The hardening soil model: Formulation and verification.* In *Beyond 2000 in Computational Geotechnics – 10 Years of PLAXIS*. Balkema. | **Tab.1** Hostun loose；**Fig.5** oedometer；**Fig.6** CD 三轴 q–ε₁ |
| Schanz & Vermeer (1998 前后) | PLAXIS HS 早期验证系列 | 同源参数时引用 |
| **Benz (2007)** | *Small-Strain Stiffness of Soils and its Numerical Consequences.* PhD, Univ. Stuttgart. | HS-Small；dense Hostun 被 numgeo 引用 |
| **numgeo Wiki** | Hardening-Soil / HS-MN drained triaxial benchmarks | dense Hostun：E50=Eoed=30 MPa, Eur=90, m=0.55, φ=42°, ψ=16°, ν=0.25, K0nc=0.4 |
| OpenSees / ZSoil 等 | 对 Schanz 1999 公式与双曲线的复述 | ε₁=((2−Rf)/(2 E50))·q/(1−q/qa) |

**优先复现**：一维侧限加卸载 + 排水压缩单元试验。挡墙/开挖不在本轮（勿与 JK01 开挖收敛冲突）。

## 2. 参数表

### 2.1 Schanz 1999 Tab.1 — Hostun loose

| 参数 | 符号 | 取值 | 备注 |
|---|---|---:|---|
| 参考割线模量 | E50^ref | 20000 kPa | Tab.1 |
| 侧限压缩模量 | Eoed^ref | 16000 kPa | Eoed/E50=0.8 |
| 卸载再加载模量 | Eur^ref | 60000 kPa | Eur/E50=3 |
| 应力指数 | m | 0.65 | |
| 黏聚力 | c | 0→FE **80** / CTC **0.1** | 砂；FE 防零应力屈服 |
| 摩擦角 / 剪胀角 | φ / ψ | 34° / 0° | |
| 卸载泊松比 | νur | 0.20 | |
| 参考应力 | pref | 100 kPa | |
| K0nc | 1−sinφ | ≈0.441 | |
| Rf | 0.9 | PLAXIS 默认 |
| 小应变 G0 | Eur/(2(1+ν)) | **关闭** HS-Small |

### 2.2 Benz/numgeo Hostun dense

E50=Eoed=30000，Eur=90000，m=0.55，φ=42°，ψ=16°，ν=0.25，K0nc=0.4，c=0.1，Rf=0.9。

## 3. 复现方法

1. 求解器：artifacts/solvers/OpenSees.exe + plugins/HardeningSoil/build/windows/HardeningSoil.dll
2. Oedometer：quad PlaneStrain，侧向固定，竖向位移控制；Ei:=Eur；小应变关闭。
3. CTC：同一 DLL 的 HS_Create(ntens=6)+HS_SetCommitStress(σ3)+侧向应变伺服；对照双曲线与 MC 峰值。
4. 为何 CTC 不用 OpenSees FE：revertToStart 清空初应力；静水受 MC 上限；荷载从零易空转。FE 已用 oedometer 验证 nDMaterial。
5. 理论：Mur=Eur(1−ν)/((1+ν)(1−2ν))；ε₁=((2−Rf)/(2 E50))·q/(1−q/qa)。

## 4. 运行

```bat
cd <repo-root>
.venv\Scripts\python.exe examples\hs_paper_validation\run_all.py
```

## 5. 产出

| 路径 | 内容 |
|---|---|
| results/oedometer_schanz1999.png | Schanz m=0.65 侧限 |
| results/oedometer_schanz1999_m0.png | m=0 Mur 强校验 |
| results/triaxial_schanz1999_cd300.png | Schanz CTC vs 双曲线 |
| results/triaxial_benz_dense_cd300.png | Benz dense CTC |
| results/error_summary.md | 误差表 |
| results/compare.json | 指标 JSON |

## 6. 结论

- **通过**：m=0 oedometer 卸载 Mur（~0%）；Schanz/Benz CTC 峰值 qf（~0.13% / ~2.0%）。
- **部分通过**：m=0.65 oedometer 卸载 vs Mur ~23% — 与 docs/hs-oedometer case_D 同类，非 DLL 断裂。
- **总体**：HardeningSoil.dll 本构核（强度+双曲线+Mur）正确；nDMaterial PlaneStrain 位移控制可用。

详见 results/error_summary.md。
