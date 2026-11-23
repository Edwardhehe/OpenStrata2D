# OpenStrata2D.App — Phase 1/2 WPF 前处理

MVVM（CommunityToolkit.Mvvm）+ HelixToolkit + SQLite + netDxf。

## 目录
```
src/Geo2D.sln
src/Geo2D.App/
  Views/       MainWindow（三栏+编辑页签）、ViewportHost（视口绑定，自动全图）
  ViewModels/  MainViewModel、TreeNode、PropertyItem、DxfLayer
  Models/      工程/网格/场景模型
  Services/    ProjectDbService、GmshMeshReader、SceneBuilder、ScriptGenerator、PythonRunner、DxfImportService、TheoryService
  Scripts/     mesh_only_template.py（嵌入资源，生成 scripts/geo2d_mesh.py）
```

## 运行
```powershell
cd <repo-root>
dotnet build Geo2D.sln -c Release
dotnet run --project Geo2D.App -c Release
```
Python 自动从工程目录向上查找 `.venv\Scripts\python.exe`（或设 `$env:GEO2D_PYTHON`）。

## 典型流程
1. 文件 → 新建矩形自重工程（或新建工程 + 草绘/DXF）
2. 页签「材料/几何/边界荷载/网格/DXF」编辑 → 「应用编辑」
3. 工具栏「剖分」→ 视口显示 mesh/model.msh
4. 「求解」由 C# 写出 Tcl，调用 OpenSees.exe，结果在 results/model.vtu、result.json；「求解」页显示与理论值对比

## 命令行自动化（同一 ViewModel 命令）
```powershell
.\OpenStrata2D.exe --new-rect .\projects\rect --mesh --solve --log .\solve.log --exit
.\OpenStrata2D.exe --new-rect .\projects\dxf --dxf-sample s.dxf --dxf s.dxf --dxf-replace --solve --exit
```
