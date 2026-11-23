# 悬臂桩开挖 — 多本构施工阶段对比

## 统一几何 / 工况

| 项 | 值 |
|---|---|
| 挖深 | **5.0 m** |
| 支护 | 圆形桩 **D=1.0 m**，间距 **s=1.5 m** |
| 嵌固 | **8.0 m**（桩长 13 m） |
| 土层 | 上部 **3 m 粉质黏土** + 下部 **20 m 砂层**（模型底 y=−23 m） |
| 平面应变等效 | \(A=\pi D^2/(4s)=0.5236\,\mathrm{m}^2/\mathrm{m}\)，\(I=\pi D^4/(64s)=0.03272\,\mathrm{m}^4/\mathrm{m}\)，\(E=30\,\mathrm{GPa}\)（一维梁 `elasticBeamColumn`） |
| 施工阶段 | ① 初始地应力(K0) → ② 激活支护桩 → ③ 开挖 5 m（钝化 `exc_clay`+`exc_sand`） |
| 对比指标 | **桩顶水平位移 ux**；开挖完成后 **桩弯矩图 M** |

域：x=0…36 m，坑半宽 10 m，桩线 x=10。

## 默认材料参数

### 粉质黏土（0 ~ −3 m）

| 本构 | 参数 |
|---|---|
| Elastic | E=18 MPa，ν=0.32，ρ=1850 |
| MohrCoulomb | 同上 + c=25 kPa，φ=22°，ψ=0° |
| HardeningSoil | E50=Eoed=18 MPa，Eur=54 MPa，m=0.5，c=25 kPa，φ=22°，ψ=0，ν=0.32（普通 HS，未勾选小应变） |

### 砂层（−3 ~ −23 m）

| 本构 | 参数 |
|---|---|
| Elastic | E=35 MPa，ν=0.30，ρ=1900 |
| MohrCoulomb | 同上 + c=1 kPa，φ=32°，ψ=2° |
| HardeningSoil | E50=Eoed=35 MPa，Eur=105 MPa，m=0.5，c=1 kPa，φ=32°，ψ=2°，ν=0.30 |

## GUI 端到端录屏（每本构一条）

```powershell
$dir = "examples/cantilever_mat_compare/out"
$exe = ".\src\Geo2D.App\bin\Debug\net8.0-windows\OpenStrata2D.exe"
# 例：弹性
& $exe --tut-mmc-cantilever "$dir\elastic\run" --tut-script "examples\cantilever_mat_compare\elastic\build.txt" --pace 900 --lang zh-CN --exit
```

或运行本目录 `run_all_record.ps1`（ffmpeg gdigrab + 四本构依次录屏）。

## 产物

- 各本构 `build.txt`：可复现 GUI draw-script
- `_today_review/cantilever_mat_compare/<mat>/`：demo.mp4、summary.json、pile_moment.csv、截图
- `results/compare_table.md` + `results/ux_compare.png` + `results/moment_compare.png`

## 约定

- 求解一律 **C# Tcl + OpenSees.exe**；禁止回落胖 `model_template`
- MohrCoulomb → `MohrCoulomb.dll`；HS → `HardeningSoil.dll`；弹性 → `nDMaterial ElasticIsotropic`。Drucker-Prager 已从产品移除，本对照表里的 DP 列仅为存档。
- 若某本构 staged 未接通：标注 **blocked** 并录到卡住处
