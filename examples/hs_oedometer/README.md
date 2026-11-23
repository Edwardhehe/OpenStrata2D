# HS 一维侧限压缩（oedometer）算例

理论（Eoed / Mur）与 `OpenSees.exe` + `HardeningSoil.dll` 单层侧限四边形对比。

## 运行

```powershell
cd <Geo2D根目录>
.\.venv\Scripts\python.exe examples\hs_oedometer\run.py
```

## 工况

| 代号 | 内容 |
|---|---|
| A | 单向 virgin 压缩（m=0） |
| B | 压缩后卸载（Mur ← Eur,ν） |
| C | 再加载 |
| D | m=0.5 应力相关压缩+卸载 |

详见 `results/theory_vs_fe.md`。
