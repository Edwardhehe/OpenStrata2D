# strip_load — 表面条形荷载（OpenSees.exe Tcl）

弹性半空间/厚层验证：对称半模型，条形均布 p=100 kPa、B=2 m。

## 运行

```powershell
cd <repo-root>
.\.venv\Scripts\python.exe examples\strip_load\run.py
```

GUI 教程：`build_nosolve.txt`。

## 说明

- 求解：`OpenStrata2D.exe` 剖分后由 C# 写 Tcl，再调用 **OpenSees.exe**。
- 绝对沉降随计算域深度变化，厚层积分仅为参考；产品金样以 Tcl 冒烟与应力扩散形态为准。
- 输出：`results/result.json`、`post.json`、`strip_load.vtu`、`compare.json`。
