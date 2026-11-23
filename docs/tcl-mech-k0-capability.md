# 真 K0 初始应力（OpenSees InitStrain 实现）

**更新**：2026-10-21（Asia/Shanghai）  **内核**：OpenSees.exe 3.8.0

## 实现

本机 OpenSees 3.8.0 无 `InitStressNDMaterial`，改用可用的
`nDMaterial InitStrain tag base ε11 ε22 ε33 ε12 ε23 ε13` + `nDMaterial PlaneStrain`包装：
对初始阶段每个单元按形心深度算有效竖向应力 σv'（逐层 γ/γsat、地下水位），取
σ0 = (−K0σv', −σv', −K0σv')，反算 ε0 = D⁻¹σ0 写入 InitStrain，quad / SSPquad / tri31 可用。
探针验证 σ = D·ε0 精确成立。

- result.json：`init_impl`（`k0-initstrain` / `gravity-fallback` / `gravity` / `none`）、`k0_fallback`、`k0_balance`（σh/σv−K0 偏差统计）
- GUI 结果摘要与日志显示「初始应力实现：K0（OpenSees InitStrain）」及校核行
- K0 启用时关闭 gravity_elastic_first

## 验证

- 矩形自重：内部单元 |σh/σv − K0| max ≈ 1.7e-8，偏差 ≈ 1e-6 kPa（tests/test_tcl_k0.py）
- 桩+支撑基坑（examples/mmc_pile_strut_pit）：**不能写成 k0 收敛**。`run.py` 实际是 `init=none`，墙激活阶段当前不收敛（`ANALYZE_RC=-3`），未理论验收。悬臂算例的 `scripts/params_staged.json` 虽写 `init=k0`，可执行入口 `run.py` 仍是 `init=none`，两边不一致。
- GUI 冒烟：施工阶段 + K0 + 阶段末 SRM 通过

## 限制

- 初始应力按单元形心计算，单元内为常值；倾斜地表/非水平层时为近似（不做平衡迭代，非水平场会产生初始变形）
- `change_mat` 重建材料会丢失 K0 初始应力（新材料不含 InitStrain）
- 阶段末 SRM 在子网格上重建自重，不映射孔压与 K0 初始应力
- 仅初始阶段（stage 0）的单元带 K0；后续激活单元按自重
- 弹塑性（DP）材料以 InitStrain 包装后屈服判据作用于总应力，K0 过大时初始即可能屈服
