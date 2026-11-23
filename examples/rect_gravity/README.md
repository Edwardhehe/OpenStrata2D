# rect_gravity — 矩形土体自重（OpenSees.exe Tcl）

产品路径验收算例：C#/脚本写出 Tcl → `OpenSees.exe` → recorder/后处理。

## 参数

| 项 | 值 |
|---|---|
| 域 | 20 m × 10 m（平面应变） |
| 材料 | ElasticIsotropic E=30 MPa，ν=0.3，ρ=1800 |
| 边界 | 底固定，左右 fix_ux |
| 理论 | δ = γH²/(2Eoed) = **21.8623 mm** |

## 运行

```powershell
cd <repo-root>
.\.venv\Scripts\python.exe examples\rect_gravity\run.py
```

GUI 鼠标教程（只建模）：`build_nosolve.txt`。

## 输出

- `results/result.json` / `post.json` / `rect_gravity.vtu`
- `results/theory_vs_fe_gravity.md` / `compare.json` / `PASS|FAIL`
- 求解工作目录：`out/tcl_rect/`（`OpenStrata2D.exe` 剖分并写出 `results/elastic_static.tcl`）

与一维侧限理论 21.8623 mm 一致。OpenSeesPy 路径已移除。
