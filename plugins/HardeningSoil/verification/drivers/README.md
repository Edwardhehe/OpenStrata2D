# HardeningSoil verification drivers

| 文件 | 作用 |
|------|------|
| `hs_extra_suite.py` | ctypes `HS_*` ntens=6：HS-Small G 衰减、ψ 剪胀、OCR vs NC、循环加卸载；OpenSees FE CD 尝试（SKIP）；悬臂对标 SKIP；渗流/梁桩 N/A |
| `hs_paper_common.py` | 自 `examples/hs_paper_validation/scripts/` 拷贝，供本目录独立 import |

论文 CTC / oedometer 仍以 `examples/hs_paper_validation`、`examples/hs_oedometer` 为主，由 `scripts/run_paper_validation.ps1` 等收集。
