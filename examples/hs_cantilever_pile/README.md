# HS 悬臂桩多层土基坑（HardeningSoil + 一维桩）

## 用户指定参数（端到端视频 / 渗流复用）

| 项 | 值 |
|---|---|
| 桩径 × 间距 | **1.0 m @ 1.2 m** |
| 开挖深度 | **4.0 m** |
| 嵌固深度 | **8.0 m**（桩长 12 m） |
| 土层 | 上层**砂** + 下层**粉质黏土**（均为 HardeningSoil） |
| 结构 | 线弹性一维梁 `elasticBeamColumn`（悬臂，无支撑） |
| 等效板 | \(A=\pi D^2/(4s)\)，\(I=\pi D^4/(64s)\)，\(E=30\,\mathrm{GPa}\) |

## 渗流复用约定

- 材料 `k`（m/s）：砂 `1e-4`，粉质黏土 `5e-8`
- 区域 `water_table_y`：初始 `-2.0 m`（地面 y=0）
- `seepage_bcs` 预留为空；录渗流视频时再加坑内外水头 / 溢出面
- **桩身不透水**：桩按一维梁建模，不进入渗流连续体；勿给桩线赋透水材料

工程写出后见 `out/tcl_hs_cantilever/case_meta.json` 与 `params.json`。

## 运行

```powershell
.\.venv\Scripts\python.exe examples\hs_cantilever_pile\run.py
.\.venv\Scripts\python.exe examples\hs_cantilever_pile\run.py --no-solve
```

力学路径：`OpenStrata2D.exe` 剖分后由 C# 写硬化土施工阶段 Tcl，加载 `HardeningSoil.dll`。

## 写出工程（供 GUI / 渗流视频复用）

```powershell
.\.venv\Scripts\python.exe examples\hs_cantilever_pile\run.py --no-solve
```

产物：`out/tcl_hs_cantilever/case_meta.json`、`params.json`（材料 k、区域 water_table_y、空 seepage_bcs）。


## 稳态渗流 GUI 视频

`powershell
# 写出/复用脚本后录屏
OpenStrata2D.exe --tut-cantilever-seepage <outdir> --pace 800 --lang zh-CN --tut-script examples\hs_cantilever_pile\build_seepage.txt --exit
`

- 绘图脚本：uild_seepage.txt（坑内外 ddseepbc 水头；桩为一维梁=不透水）
- tag：e2e-cantilever-seepage-video
