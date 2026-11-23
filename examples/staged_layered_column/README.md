# 多层土施工阶段：逐步卸土与逐步填土

侧限土柱（底固定、两侧不发生水平位移），三层土各 4 m。弹性、摩尔-库仑、硬化土都走产品施工阶段求解，并与一维侧限理论对照。

- **卸土**：三层就位 → 挖去上层填土 → 再挖去粉土。回弹按剩余土层积分。
- **填土**：先只有底层黏土 → 填粉土 → 再填上层填土。沉降从初始地应力清零后起算。

弹性与摩尔-库仑（应力保持在屈服面内）用侧限模量 Eoed。硬化土卸土用 Mur(σ)，填土用 Eoed(σ)。

```powershell
cd <Geo2D根目录>
.\.venv\Scripts\python.exe examples\staged_layered_column\run.py
```

结果见 `results/theory_vs_fe.md` 与 `results/compare.json`。
