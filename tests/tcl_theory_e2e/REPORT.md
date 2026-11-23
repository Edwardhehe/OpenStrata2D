# Tcl 理论解端到端

脚本由 `src/Geo2D.App/Services/Tcl/` 的 C# Writer 写出，求解器用 `artifacts/solvers/OpenSees.exe`。

| 算例 | Writer | 结果 | 对照 |
|---|---|---|---|
| `elastic_static` | `TclElasticStaticWriter` | 通过 | 侧限土柱自重。平面应变 εx=εz=0，σyy=−ρg(H−y)，σxx=ν/(1−ν)σyy，顶面 uy=-0.00349797 m。 |
| `mc_static` | `TclDpStaticWriter` | 通过 | 同弹性土柱。c=200 kPa，自重应力在屈服面内，摩尔-库仑退化为同一弹性解。 |
| `mixed_static` | `TclMixedStaticWriter` | 通过 | 下半弹性、上半硬化土，侧限土柱。竖向平衡与本构无关：σyy 的绝对值等于 ρg(H−y)。水平应力不对照。 |
| `hs_static` | `TclHsStaticWriter` | 通过 | 材料行写入 K0 场（压缩为正）：σv=ρg(H−y)，σh=K0 σv，K0=1−sinφ。平衡后积分点竖向应力满足 σyy 的绝对值等于 ρg(H−y)（拉正）。水平应力被平衡步改写，不与 K0 对照。 |
| `elastic_staged` | `TclStagedWriter` | 通过 | 弹性土选 K0 时自动改重力加载。阶段 0 与弹性土柱的位移、应力相同。 |
| `hs_staged` | `TclHsStagedWriter` | 通过 | 阶段 0 位移为 0，应力为 K0 场。阶段 1 加均布 q=20 kPa 后，竖向平衡给出 σyy=−(ρg(H−y)+q)。 |
| `seepage` | `TclSeepageSteadyWriter` | 通过 | 水平稳态渗流，左右水头 10 m 与 0，上下不透水。总水头 h=10(1−x/L)。 |
| `eigen` | `TclEigenModalWriter` | 通过 | 底固定顶自由、侧向约束土柱的一阶轴向特征值 λ=[π/(2H)]² M/ρ = 3459.9，M 为侧限模量。 |
