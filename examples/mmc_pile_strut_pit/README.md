# MMC 排桩+内支撑基坑（施工阶段）

OpenSees Tcl。土为摩尔-库仑；墙 beam；内支撑 truss 分阶段激活。

```powershell
.\.venv\Scripts\python.exe examples\mmc_pile_strut_pit\run.py
```

**当前不收敛，未理论验收。** `run.py` 的初始应力是 `init=none`（不是 k0）。墙和超载在后一阶段激活时 `ANALYZE_RC=-3`。以前写的墙顶约 -0.25 mm 是历史数，不是这次复算。
