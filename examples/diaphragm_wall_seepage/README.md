# 悬臂地连墙止水帷幕基坑渗流（绕流）

## 模型要点
- 几何：坑内开挖面 y=-6（x=0~15）；止水帷幕为墙位空腔缺口 x∈[15,16]、y∈[-12,0]（无连续体 → 不透水）；墙趾 y=-12 以下土体连通 → 模拟绕流。
- 土体渗透系数 k = 8 m/d = 9.259259e-5 m/s（程序内部单位 m/s）。
- 渗流 BC：坑内开挖面压力水头 = 0（head_type=pressure → 总水头 h=y=-6）；坑外地表总水头 = -2 m。
- 分析：稳态渗流（analysis seepage），OpenSees 后端。

## 成功算例工程
本地演示工程目录（不随仓库分发）

## 主要结果（已收敛）
- converged = true
- 总水头 h ∈ [-6.000, -2.000] m
- 最大孔压 u_max = 170.48 kPa
- 最大水力梯度 i_max = 0.51
- 最大达西流速 v_max = 4.722e-5 m/s
- 网格：1593 节点 / 1494 单元
- 绕流证据：墙左(坑内,14.5,-8) h≈-5.65 m；墙右(坑外,16.5,-8) h≈-2.92 m；墙趾下(15.5,-12.5) h≈-4.22 m（中间过渡，流线绕墙底）

## 运行（GUI 教程录制）
```powershell
# 可用仓库内该算例的脚本自行录制
OpenStrata2D.exe --tut-dam-seepage <outdir> --tut-script examples/diaphragm_wall_seepage/build_nosolve.txt --pace 850 --lang zh-CN --exit
```

脚本：`build_nosolve.txt`（与 `build_cutoff_notch.txt` 同内容，缺口空腔帷幕）。