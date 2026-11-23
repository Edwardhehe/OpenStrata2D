# 放坡开挖强度折减 (SRM) 算例

## 几何
- 域：x=0~50 m，y=-10~10 m
- 坡高 H=10 m，坡面 45°（坡脚 (20,0) → 坡顶 (30,10)）
- 施工阶段：初始全断面 → 钝化左上楔体形成放坡

## 材料（均质 Mohr-Coulomb）
- γ=20 kN/m³，c=12.38 kPa，φ=20°，ψ=0°，E=100 MPa，ν=0.3
- 经典 Dawson/Griffiths 类 FoS≈1.0 参考工况

## 结果
- **当前不收敛，未做理论验收。** `run_slope_cut_srm.py` 写的是 `init=none`。真摩尔-库仑在重力式初应力下开挖，staged / independent 复算都是 `ANALYZE_RC=-3`，不能把历史 Fs=0.95 当成现行通过结果。
- 同几何换成弹性土可以跑完施工阶段。不要靠放宽求解容差把这条算例标成通过。
- 旧文档里的 Fs=0.95（45° 坡，0.8/0.9 收敛、1.0 破坏）来自已删除的核对脚本，只作历史记录。

## 云图
见本算例 `out/`：
- srm_*.png：临界强度状态下的 |u| / 塑性比例 / uy
- stage_end_*.png：开挖阶段末场

## 复算
```
python examples/slope_cut_srm/run_slope_cut_srm.py
python examples/slope_cut_srm/finalize_plots.py
```
