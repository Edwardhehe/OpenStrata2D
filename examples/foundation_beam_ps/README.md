# 平面应变：顶部弹性地基梁 + 跨中集中荷载

土体平面应变 + 顶边弹性梁（孪生节点耦合），跨中竖向集中力；输出变形云图、土应力云图、梁弯矩图。
产品路径：`TclElasticStaticWriter`（混 ndf 用 Penalty + `NormUnbalance`）。手写对照：`run_model.tcl`。

## 环境与重跑

- OpenSees: `artifacts/solvers/OpenSees.exe` (3.8.0)
- 工程根: 仓库根目录
- Python: matplotlib + numpy

产品生成器（C# Tcl + OpenSees.exe）：

```powershell
./.venv/Scripts/python.exe examples/foundation_beam_ps/run.py
```

手写 Tcl 对照：

```powershell
$ose = "artifacts/solvers/OpenSees.exe"
$dir = "examples/foundation_beam_ps"
New-Item -ItemType Directory -Force -Path "$dir/out","$dir/figs" | Out-Null
Push-Location "$dir/out"
& $ose "$dir/run_model.tcl" 2>&1 | Tee-Object "$dir/out/run.log"
Pop-Location
python "$dir/plot_results.py"
```

绘图脚本把三张 png 写到本算例的 `figs/` 目录。

## 模型参数（可微调）

| 项 | 取值 |
|----|------|
| 土域 | 宽 L=30 m，高 H=12 m |
| 网格 | nx=40, ny=16（约 0.75 m） |
| 土本构 | ElasticIsotropic，E=40 MPa，ν=0.3，PlaneStrain SSPquad |
| 边界 | 底固支；两侧 ux=0 |
| 梁 | 混凝土条基量级：E=30 GPa，A=0.8 m2，I=0.8^3/12≈0.04267 m4 |
| 耦合 | 顶边孪生节点 tag=10000000+土节点，equalDOF 1 2，Penalty 1e12 |
| 荷载 | 跨中土节点竖向 P=300 kN（向下） |
| 单位 | N, m, Pa |

## 关键结果（本机一次跑通）

- **ANALYZE_RC=0**，VERDICT=PASS_foundation_beam_ps
- equalDOF 残差：max|dux|≈1.6e-8，max|duy|≈2.8e-7（Penalty 柔度量级）
- **跨中 uy** = **-5.451 mm**（纯简支参考 δ=PL^3/(48EI)≈131.8 mm；比值≈0.041）
- **MAX|M|** = **403.5 kN·m**（纯简支 M=PL/4=2250 kN·m；比值≈0.179）
- **底中 σyy** ≈ **-16.13 kPa**（压缩为负）
- 顶中附近单元 σyy ≈ -30.2 kPa（应力泡中心）

土支承使挠度与弯矩均远小于纯梁，符合弹性地基梁预期；弯矩图跨中正峰值、近端略有负弯矩。

## 交付文件

| 路径 | 说明 |
|------|------|
| run_model.tcl | 可复现 OpenSees 模型 + CSV 导出 |
| plot_results.py | 变形 / 应力 / 弯矩三图 |
| out/run.log | 求解日志 |
| out/summary.txt | 关键数字 |
| out/nodes_disp.csv | 节点位移 |
| out/ele_stress.csv | 单元应力（含 σyy、von Mises） |
| out/beam_moment_nodes.csv | 梁轴弯矩 |
| figs/01_deformation_uy.png | 变形云图 uy |
| figs/02_soil_stress.png | σyy + von Mises |
| figs/03_beam_moment.png | 梁弯矩图（标跨中） |

桌面副本前缀：foundation_beam_ps__*.png

## 耦合约定（对齐生产 TclStructElems / TclMixedDof）

1. 土 ndf=2 + SSPquad PlaneStrain
2. 梁孪生先切 ndf=3 建节点与 elasticBeamColumn，再切回 ndf=2
3. equalDOF soil twin 1 2；写前 setNodeDisp twin <- soil -commit
4. 混 ndf：constraints Penalty 1e12 + test NormUnbalance（勿 NormDispIncr）