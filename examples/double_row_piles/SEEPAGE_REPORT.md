# 双排桩算例 × 稳态渗流（MIDAS GTS 半耦合：孔压继承）

> **本报告已过期，仅作历史记录。**（标注于 2026-11-10）
> 报告引用的 `tests/verify_seepage.py` 已从仓库删除；现行渗流 Tcl 由 C# 的
> `Services/Tcl/TclSeepageSteadyWriter` 写出，半耦合编排在 `Services/Solve/StagedSeepageCoupling`。

日期：2026-10-10（Asia/Shanghai）  
基线：`example-seepage-double-piles`（119f75c）之上改为半耦合。

## 接法（对齐 MIDAS GTS 半耦合）

1. **稳态渗流线性**：同阶段勾选 `seepage=1` 时，先在激活土体上一步解 `∇·(k∇h)=0`，得节点水头/孔压（现有 FEM）。
2. **力学用更新后的孔压做有效应力**（`σ' = σ − u` 等价路径）：
   - `pore()` 优先用 `seep_h`；水位以上默认 `u=0`（`max(0, h−y)`）；
   - 饱和区用**浮重度**；区域/开挖界面孔压差经 `water_jumps` 进入节点力；
   - **默认不再施加**渗流体积力 `−γ_w∇h`（`SEEPAGE_BODY_FORCE=False`）。此前同阶段降水不收敛、且不像 GTS 半耦合的根因即该体力。
3. 无渗流勾选时：保留上一阶段孔压场，或退化为水位线静水孔压。
4. `steps` **仅作力学增量**（水位/孔压变化引起的 ΔF），不为渗流体力服务。

`build.txt`：

```text
addstage 坑内降水至-9m seepage=1 steps=10
```

材料渗透系数 k（m/s）：

| 材料 | k (m/s) | 依据 |
|------|---------|------|
| fill 杂填土 | 1e-5 | 填土中等渗透 |
| clay 粉质黏土 | 5e-8 | 粉质黏土典型 1e-8～1e-7 |
| sand 中砂 | 2e-4 | 中砂典型 1e-4～5e-4 |
| rock 强风化 | 1e-6 | 裂隙岩偏低渗透 |

## 怎么跑

```powershell
cd <repo-root>
dotnet build src\Geo2D.App\Geo2D.App.csproj -c Release
$exe = "src\Geo2D.App\bin\Release\net8.0-windows\Geo2D.App.exe"
$proj = "$env:TEMP\geo2d_double_row_piles_seep"
Remove-Item -Recurse -Force $proj -ErrorAction SilentlyContinue
$log = "examples\double_row_piles\out\run_gui_semocouple.log"
$p = Start-Process $exe -ArgumentList "--new-empty `"$proj`" --draw-script examples\double_row_piles\build.txt --log `"$log`" --exit" -PassThru
$p.WaitForExit(600000)
```

## 关键结果

网格约 **1705 节点 / 1632 单元**。阶段 0–5 与历史一致；阶段 6 半耦合 **收敛**（全程约 **46.6 s**）。

### 阶段 6「坑内降水至 −9 m」对比

| 量 | 无渗流（静水+测压线） | 半耦合（孔压继承，无 −γw∇h） | 旧：渗流体力（legacy） |
|----|----------------------|-------------------------------|------------------------|
| max\|u\| (mm) | 31.303 | **22.987** | 29.928 |
| 前排桩 max ux (mm) | −31.139 | **−17.238** | −27.540 |
| 后排桩 max ux (mm) | −29.837 | **−16.301** | −26.337 |
| 连梁 N (kN/m) | [57.24, 60.49] | **[42.02, 45.19]** | [50.29, 53.60] |
| seepage / 节点 | false / 0 | true / **1378** | true / 1378 |
| steps | — | **10**（仅力学） | 40（曾为体力服务） |

半耦合关闭体积力后，同阶段降水以孔压继承驱动有效应力变化，位移/内力相对「纯测压线静水」与「带 −γw∇h」均有差别（演示参数，非设计取值）。

### 渗流场采样（阶段 6）

稳态解：`h ∈ [-9, -2] m`，Dirichlet 162 点。

| 点 | (x,y) | h (m) | u (kPa) |
|----|-------|-------|---------|
| pit | (5, −10) | −7.996 | 19.66 |
| between | (12, −6) | −7.191 | 0.00 |
| retained | (25, −6) | −3.103 | 28.42 |
| retained_deep | (25, −12) | −4.099 | 77.51 |

同深度 y=−6：桩间孔压 0、坑外 28.4 kPa；水头沿程非水平。

## 实现要点

- `SEEPAGE_BODY_FORCE = False`（可改 True 调试旧体力路径）。
- 同阶段：`resolve_seepage` → `F_target`（浮重度 + 孔压跳跃，默认无 ∇h 体力）→ `steps` 力学增量。
- 校验：`tests/verify_seepage.py`、`SeepageTests` 断言半耦合=孔压继承、默认无体力。
- 本地 git only；不提交 `project.db`、`scripts/geo2d_model.py`、`scripts/_*.py`。

## 路径

| 项 | 路径 |
|----|------|
| 算例脚本 | `examples/double_row_piles/build.txt` |
| 本报告 | `examples/double_row_piles/SEEPAGE_REPORT.md` |
| 数值摘要 | `examples/double_row_piles/out/summary_compare.json` |
| 半耦合求解日志 | `examples/double_row_piles/out/run_gui_semocouple.log` |
