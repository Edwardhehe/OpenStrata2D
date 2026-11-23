> **本报告已过期，仅作历史记录。**（标注于 2026-11-10）
> 报告引用的 `tests/test_tcl_mech_m*.py`、`tests/test_tcl_seepage_m4.py`、`tests/verify_srm.py`、
> `tests/verify_seepage.py`、`tests/test_tcl_pit_smoke.py` 均已从仓库删除，数据不可复现。
> 当前验证口径见 `docs/supported-calculations.md` 与 `tests/tcl_theory_e2e/REPORT.md`。
> 产品已移除 Drucker-Prager；下文出现的该本构只属于这份历史对比。

# Geo2D 经典力学 / 金样对比报告

- **日期**：2026-10-20 23:48 Asia/Shanghai
- **工作副本**：仓库根目录
- **计算内核**：OpenSees 3.8.0（默认 Tcl/`OpenSees.exe`；渗流默认 opensees）
- **原则**：凡计算内核一律 OpenSees；与解析/公认金样对比；本地回归未 push

## 汇总表

| 模型 | 参考解 | 数值结果 | 相对误差 | 通过？ | 来源 |
|---|---|---|---|---|---|
| 矩形自重沉降（弹性 continuum） | 1D 约束模量 δ=γH²/(2Eoed)=21.8623 mm | uy=-21.8623 mm (Tcl/OpenSees.exe) | ~0% | 通过 | tests/test_tcl_mech_m1.py E1；examples/rect_gravity |
| 分层模量（两层异模量） | 金样 -13.9676 mm | uy=-13.9676 mm (Tcl) | ~0% | 通过 | tests/test_tcl_mech_m1.py E2 |
| 竖向柱均压 vs E′ 解析 | qH/E′=24.7619 mm | FE=24.7619 mm | ~0% | 通过 | tests/test_tcl_mech_m1.py C1 |
| Drucker-Prager 条基 strip_dp | 金样 -17.8222 mm；Prandtl q/qu≈0.33 局部屈服 | uy=-17.8222 mm；yielded=759/5600 | ~0% | 通过 | tests/test_tcl_mech_m2.py G1 |
| DP 高粘≈弹性 strip_dp_el | 金样 -14.7953 mm | uy=-14.7953 mm；yielded=0 | ~0% | 通过 | tests/test_tcl_mech_m2.py G2 |
| 施工阶段：单阶段重力=静力金样 | -21.8623 / -13.9676 mm | 同金样（Tcl staged） | ~0% | 通过 | tests/test_tcl_mech_m3.py S1/S1b |
| 施工阶段：开挖卸荷回弹 | 1D qH/M = 5.46557 mm | dUy=5.46557 mm | ~0% | 通过 | tests/test_tcl_mech_m3.py S4 |
| 施工阶段：回填沉降 | -qH/M = -5.46557 mm | dUy=-5.46557 mm | ~0% | 通过 | tests/test_tcl_mech_m3.py S5 |
| 基坑墙+支撑多阶段 Tcl | 冒烟完成 targets=6；双轨 openseespy | backend=tcl solver=opensees-exe-staged | — | 通过（冒烟） | tests/test_tcl_pit_smoke.py |
| 稳态渗流 twoNodeLink 比拟 | 与自研 FEM 同 Ke；双轨 max|dh|<1e-6 | max|dh|≈1e-15 | ~0% | 通过 | tests/test_tcl_seepage_m4.py；verify_seepage.py |
| SRM 均质 45° 坡 | Dawson/Griffiths 经典 FoS≈1.0 | Fs=0.9500（产品 Tcl 后端 OpenSees.exe；OpenSeesPy 双轨同 0.9500） | 5% | 通过 | tests/verify_srm.py、tests/test_tcl_srm.py |
| 悬臂梁 PL³/3EI | 2.6042 mm | FE=2.6042 mm | ~0% | 通过 | tests/test_tcl_mech_m3b.py C4 |
| 弹簧支座 F/k | -1.000000 mm | uy=-1.000000 mm | ~0% | 通过 | tests/test_tcl_mech_m3b.py C5 |
| 强制位移 sp | uy=-0.005 m | uy=-0.005 | ~0% | 通过 | tests/test_tcl_mech_m3b.py C_sp |
| 预加力 Truss+InitStress | Tcl 写出并 analyze 成功 | ux_j≈9.71e-5 m | — | 通过 | tests/test_tcl_mech_m3b.py |

## 测试套件本次重跑

| 套件 | PASS | FAIL | SKIP | 脚本 |
|---|---:|---:|---:|---|
| m1 | 13 | 0 | 4 | `tests/test_tcl_mech_m1.py` |
| m2 | 19 | 0 | 3 | `tests/test_tcl_mech_m2.py` |
| m3 | 16 | 0 | 3 | `tests/test_tcl_mech_m3.py` |
| m3b | 25 | 0 | 0 | `tests/test_tcl_mech_m3b.py` |
| seepage_m4 | 11 | 0 | 0 | `tests/test_tcl_seepage_m4.py` |
| pit | 8 | 0 | 0 | `tests/test_tcl_pit_smoke.py` |
| srm | 11 | 0 | 0 | `tests/verify_srm.py` |
| seepage_verify | 19 | 0 | 0 | `tests/verify_seepage.py` |

**总判定**：全部通过（各套件 FAIL=0）

## 已知偏差与缺口

- 真 K0 / InitStressNDMaterial：本机 OpenSees 3.8.0 无该材料；method=k0 → gravity+reset_ref（docs/tcl-mech-k0-capability.md）
- SRM 已切到产品 Tcl 后端（OpenSees.exe，严格试算 adaptive=False）；阶段末耦合 SRM 在 Tcl 阶段路径写出 Fs；DP+结构单元 SRM 仍回落 OpenSeesPy（result.backend 标明）
- 基坑 Tcl staged post.structs 力后处理未与 OpenSeesPy 完全对齐
- 渗流 twoNodeLink -orient 有 WARNING（可忽略）；非饱和/瞬态/各向异性 k 未做
- 静水压力墙 γw H²/2：见历史 tests/TEST_REPORT.md / bench_stages hydro

## 本次修复

1. `tests/test_tcl_seepage_m4.py` S4：默认渗流后端期望改为 `opensees`（对齐 M5）
2. `tests/verify_seepage.py`：启动时设置 `GEO2D_ROOT`，避免 temp 模板无法 import `tcl_mech`
3. `tests/verify_srm.py`：子进程传入 `env=`（原先构造未使用）；设 `GEO2D_ROOT` + `GEO2D_MECH_BACKEND=openseespy`
4. `docs/tcl-seepage-m4-checklist.md`：默认后端描述同步 M5

## 产物路径

- 仓库：`docs/classic-compare/report.md`
- 演示同步目录见本报告同目录下的各 `run_*.txt`

## 参考解来源简述

| 类别 | 来源 |
|---|---|
| 矩形自重 / 分层 | 一维约束模量（oedometric）解析；金样 -21.8623 / -13.9676 mm |
| 柱均压 | ε=q/E′ 解析 |
| DP 条基 | 历史 OpenSeesPy 金样 + Prandtl 承载力量级 |
| 施工阶段卸荷/回填 | 一维 qH/M |
| 渗流 | 与同 Ke 的 Python FEM 双轨；Dirichlet 水头 |
| SRM | Dawson/Griffiths 类 45° 均质坡 FoS≈1 |
| 梁/弹簧 | PL³/3EI；F/k |



## 2026-10-21 增补：SRM 后端 / 真 K0 / 稳态渗流

| 项 | 金样 | 结果 | 后端 | 测试 |
|---|---|---|---|---|
| SRM 45° 坡 | 经典 FoS≈1.0 | Fs=0.95（Tcl）= 0.95（OpenSeesPy） | OpenSees.exe (Tcl) | verify_srm 11/11、test_tcl_srm 17/17 |
| 阶段末 SRM | 阶段路径写 Fs | srm_coupled[].Fs 非空 | Tcl | test_tcl_srm |
| K0 初始应力 | σh=K0·σv' 解析 | |σh/σv−K0| ≤ 2e-8 | OpenSees nDMaterial InitStrain | test_tcl_k0 46/46 |
| 稳态渗流 | 一维解析线性水头 + OpenSeesPy 双轨 | 一致 | OpenSees.exe (seepage-tcl) | test_seepage_analysis 16/16 |
