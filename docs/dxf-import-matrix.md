# DXF 导入测试矩阵

生成时间（Asia/Shanghai）：2026-11-04 07:44:55 UTC+8

通过 `DxfImportService.Load` 实机验证（含 `$LTSCALE≤0` 文本预处理）。

| 用例 | 版本 | LTSCALE | 导入成功 | 图层数 | 实体计数 | 备注 |
|---|---|---|---|---|---|---|
| LTSCALE=0 + AC1024（用户样例） | AC1024 | 0.0 | 是 | 1 | closed=0 open=0 lines=16 arcs=0 | 已预处理 LTSCALE→1.0 |
| LTSCALE=0 + AC1024（合成） | AC1024 | 0.0 | 是 | 1 | closed=0 open=0 lines=1 arcs=0 | 已预处理 LTSCALE→1.0 |
| LTSCALE=1 正常 2000 | AC1015 | 1.0 | 是 | 1 | closed=0 open=0 lines=1 arcs=0 | 直接加载 |
| LTSCALE=1 正常 2010 | AC1024 | 1.0 | 是 | 1 | closed=0 open=0 lines=1 arcs=0 | 直接加载 |
| LTSCALE=1 正常 2018 | AC1032 | 1.0 | 是 | 1 | closed=0 open=0 lines=1 arcs=0 | 直接加载 |
| 仅 LINE | AC1015 | 1.0 | 是 | 1 | closed=0 open=0 lines=1 arcs=0 | 直接加载 |
| 闭合 LwPolyline（土层） | AC1015 | 1.0 | 是 | 1 | closed=1 open=0 lines=0 arcs=0 | 直接加载 |
| 开多段线+圆弧（WriteLineSample） | AC1015 | 1.0 | 是 | 1 | closed=1 open=0 lines=3 arcs=1 | 直接加载 |
| R12/AC1009 过低版本 | AC1009 | 1.0 | 否 | 0 | - | DXF 版本过低（AutoCad12），需要 AutoCAD 2000 及以上。 |
| 中文图层名 + LTSCALE=0 | AC1015 | 0.0 | 是 | 1 | closed=0 open=0 lines=1 arcs=0 | 已预处理 LTSCALE→1.0 |
| 空 ENTITIES | AC1015 | 1.0 | 是 | 0 | closed=0 open=0 lines=0 arcs=0 | 直接加载 |

## 复验

```bash
dotnet test src/Geo2D.Tests/Geo2D.Tests.csproj --filter FullyQualifiedName~DxfImport
```

样例夹具目录：`docs/dxf-fixtures/`。用户原始样例：`%LOCALAPPDATA%\Temp\os2d_check.dxf`。
