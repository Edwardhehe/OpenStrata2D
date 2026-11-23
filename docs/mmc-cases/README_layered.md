# 多层土分层回填压缩（MMC）

OpenSees Tcl 内核。产品 `MohrCoulomb` 写 `nDMaterial MohrCoulomb`。

## 运行

```powershell
cd <repo-root>
.\.venv\Scripts\python.exe examples\mmc_layered_backfill\run.py
```

## 结果（本机）

| 工况 | 理论 δ (mm) | FE (mm) | 相对误差 |
|---|---:|---:|---:|
| A 超载分层总和（ρ=0, q=50 kPa） | 13.9286 | -13.9286 | ~0% |
| B 分层回填（界面 y=-5） | 13.6639 | -13.6639 | ~0% |

详见 `results/theory_vs_fe.md`、`results/compare.json`。
材料对应见 `MMC_OpenSees_mapping.md`。
