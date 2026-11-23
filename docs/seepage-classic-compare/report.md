> **本报告已过期，仅作历史记录。**（标注于 2026-11-10）
> 报告引用的 `tests/test_seepage_classic_compare.py` 已从仓库删除，数据不可复现。
> 当前验证口径见 `docs/supported-calculations.md` 与 `tests/tcl_theory_e2e/REPORT.md`。
> `results.json` 与 `figures/` 保留为当时的留档。

# 稳态渗流经典案例对比报告

- **日期**：2026-10-21 Asia/Shanghai
- **仓库**：本仓库根目录
- **求解路径**：OpenSees 3.8.0 Tcl（`analysis=seepage`，`GEO2D_SEEPAGE_BACKEND=opensees`，twoNodeLink 渗流类比）
- **检查项**：通过 15 / 失败 0 / 跳过 0
- **对比表行**：通过 9 / 合计 9
- **结果 JSON**：[results.json](results.json)

## 案例清单

| 编号 | 案例 | 说明 |
|---|---|---|
| C1 | 一维水平定水头差 | 左/右水库水头 10 / 4 m，体区 k=1e-5 m/s；解析水头线性、i=Δh/L、v=k·i |
| C2 | 分层串联 | 层A k=2e-05、L=8；层B k=5e-06、L=8；q=ΔH/Σ(L/k) |
| C3 | 堤坝/板桩绕流 | 上游 0.0 / 下游 -5.0 m；截水墙 k≈0；OpenSees.exe Tcl |
| C4 | 无水位线 | 去掉全部 water_table_y；应 converged=false 并给出中文提示 |

## 对比表

| 案例 | 指标 | 理论值 | 计算值 | 相对误差 | 容差 | 是否通过 |
|---|---|---|---|---|---|---|
| C1 一维水平定水头差 | max|h-h_analytic| (m) | 0 | 3.6838e-05 | 3.6838e-05 | 5.0000e-03 | 通过 |
| C1 一维水平定水头差 | i = Δh/L | 0.375 | 0.375006 | 1.4823e-05 | 0.01 | 通过 |
| C1 一维水平定水头差 | v = k·i (m/s) | 3.7500e-06 | 3.7501e-06 | 1.4823e-05 | 0.01 | 通过 |
| C2 分层串联（kA≠kB） | 界面水头 h_i (m) | 8.4 | 8.39999 | 1.1430e-06 | 0.02 | 通过 |
| C2 分层串联（kA≠kB） | v≈q=ΔH/Σ(L/k) (m/s) | 4.0000e-06 | 4.0001e-06 | 2.0828e-05 | 0.05 | 通过 |
| C2 分层串联（kA≠kB） | i_max≈q/kB | 0.8 | 0.800002 | 2.1893e-06 | 0.08 | 通过 |
| C3 堤坝/板桩绕流 | 水头区间 [Hd,Hu] | [-5.0,0.0] | [-5.0000,0.0000] | 0 | 0 | 通过 |
| C3 堤坝/板桩绕流 | 墙下中线水头介于两侧 | (-5.0,0.0) | -2.44799 | — | — | 通过 |
| C4 无水位线/无水头边界 | converged=false + 中文提示 | 友好报错（有效水头边界不足） | 稳态渗流未求解：自由边界上有效水头边界不足（请为区域设置水位或测压线） | — | — | 通过 |

## 附图

- case1: ![case1](figures/case1_1d_head.png)
- case2: ![case2](figures/case2_layered_head.png)
- case3: ![case3](figures/case3_dam_head.png)

## 解析公式摘要

### C1 一维水平

$$h(x)=H_1+(H_2-H_1)\frac{x-x_L}{L},\quad i=\frac{|H_1-H_2|}{L},\quad v=k\,i$$

### C2 串联分层

$$q=\frac{\Delta H}{L_A/k_A+L_B/k_B},\quad h_i=H_L-q\frac{L_A}{k_A},\quad i_A=q/k_A,\ i_B=q/k_B$$

### C3 堤坝/板桩

无简单闭合解析解；以 OpenSees.exe Tcl 渗流为准，检查 Dirichlet 边界区间与墙下中线定性。

### C4 无水头边界

自由边界无有效水位 → 稳态渗流拒绝求解，`converged=false`，提示补充水位/孔压边界。

## 复现

```text
.\.venv\Scripts\python.exe tests\test_seepage_classic_compare.py
```

勿 push；勿暂存 `project.db`、`scripts/geo2d_model.py`。
