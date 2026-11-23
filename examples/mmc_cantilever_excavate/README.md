# MMC 悬臂开挖（施工阶段）

OpenSees Tcl。土 `MohrCoulomb` 写自制 `nDMaterial MohrCoulomb`；墙 beam；无内支撑。

```powershell
.\.venv\Scripts\python.exe examples\mmc_cantilever_excavate\run.py
```

**当前不收敛，未理论验收。** `run.py` 写 `init=none`；同目录 `scripts/params_staged.json` 却是 `init=k0`，以 `run.py` 为准。墙激活阶段 `ANALYZE_RC=-3`。以前写的墙顶 ux ≈ -2.63 mm、Rankine 粗估 ≈ 3.33 mm 是历史数，不是这次复算。
