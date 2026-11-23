# HardeningSoil verification

对齐 `plugins/MohrCoulomb/verification/`：`drivers/` · `scripts/` · `figures/` · `results/` · `logs/` + `REPORT.md` / `验证报告.md`。

## 一键

```powershell
.\plugins\HardeningSoil\verification\scripts\run_all.ps1
```

仅本轮额外（小应变 / ψ / OCR / 循环 / FE-CD SKIP 记录）：

```powershell
.\plugins\HardeningSoil\verification\scripts\run_full_extra.ps1
```

## 产出

- `results/peak_summary.csv`、`results/full_summary.csv`
- `results/extra/*`（CSV/JSON/PNG）
- `figures/small_strain_G_decay.png`、`psi_dilatancy.png`、`ocr_vs_nc.png`、`cyclic_hysteresis.png`
- 报告：`REPORT.md`、`验证报告.md`（同文）

**勿 commit/push**（除非 Leo 明确要求）。