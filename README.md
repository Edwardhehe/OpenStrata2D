# OpenStrata2D

OpenStrata2D is a **2D** finite-element program for geotechnical and excavation engineering. The desktop interface is **WPF on .NET 8**. Mechanical, seepage, and modal analyses are solved by **OpenSees** (Tcl and `OpenSees.exe`).

Public repository: [https://github.com/Edwardhehe/OpenStrata2D](https://github.com/Edwardhehe/OpenStrata2D)

**Status:** OpenStrata2D is currently in **preview**. Interfaces, file formats, and documented workflows may change before a stable release.

- [Features](#features)
- [Screenshots](#screenshots)
- [Build and run](#build-and-run)
- [Documentation](#documentation)
- [License](#license)
- [Contact](#contact)

[中文说明](#openstrata2d-中文)

## Features

Typical workflow: geometry → faces → materials and properties → mesh → boundaries and loads → construction stages and analysis cases → solve → post-processing.

- **Geometry.** Sketch lines, polylines, rectangles, circles, and arcs in the viewport, or import **DXF**. Closed loops can be turned into faces and split by existing lines.
- **Meshing.** 1D (lines) and 2D (faces) meshes are generated with **Gmsh**, with size controls on edges and faces.
- **Materials and properties.** Soil constitutive models currently include **elastic**, **Mohr–Coulomb**, and **Hardening Soil** (when the Hardening Soil plugin is available). Permeability can be set for seepage. Line properties include truss and beam members.
- **Boundaries and loads.** Mechanical constraints (supports and rollers), nodal forces, edge pressures, and gravity. For seepage, nodal head, seepage-face conditions, and a regional water table or piezometric line are available.
- **Structural extract.** Truss and beam members can be extracted from selected geometry lines and are re-extracted after meshing so that they share the intended connectivity with the soil mesh.
- **Analysis types.** Static analysis, **construction-stage** analysis (geostatic initial stress; activate or deactivate mesh, supports, and loads), slope stability by **strength reduction (SRM)**, **steady seepage**, and **eigenvalue (modal)** analysis.
- **Post-processing.** Contours of displacement and stress; seepage total head, pore pressure, gradient, and Darcy velocity; member force diagrams; section cuts; node/element query; plastic-zone display; stage-history curves; and export (including PNG, tables, and VTU/PVD).

The interface language can be switched between English and Chinese.

## Screenshots

Figures below are cropped from real UI captures so that only the modeling viewport, tool windows, and result plots are shown.

![Geometry of an excavation outline](docs/readme-images/en/geometry.png)

*Geometry of an excavation outline in the main viewport.*

![2D mesh with size controls](docs/readme-images/en/mesh.png)

*A 2D face mesh generated with edge size controls (Gmsh).*

![Meshed model with supports and surcharge](docs/readme-images/en/mesh-loads.png)

*Two-layer mesh with base and side supports, gravity, and a surface surcharge.*

![Hardening Soil material dialog](docs/readme-images/en/material-hs.png)

*Hardening Soil material parameters, including a permeability tab for seepage.*

![Construction stage manager](docs/readme-images/en/stages.png)

*Construction stage manager: geostatic initial stress, stage order, and activate / deactivate lists.*

![Analysis case set to construction stages](docs/readme-images/en/analysis-staged.png)

*An analysis case with the solution type set to construction stages. Slope stability (SRM) and eigenvalue options are on the same dialog.*

![Post-processing panel](docs/readme-images/en/post.png)

*Post-processing panel: contours, member forces, sections, query, plastic zone, stage history, and export.*

![Post-processing view of total-head contours](docs/readme-images/en/seepage-head.png)

*OpenStrata2D post-processing: total-head contours after a steady seepage analysis (flow around a cut-off wall).*

## Build and run

OpenStrata2D runs on **Windows** (x64) with **.NET 8**.

Open **`OpenStrata2D.sln`** in **Visual Studio 2022** (workload **.NET desktop development**, plus the .NET 8 SDK). The startup project is `src/Geo2D.App`.

```powershell
dotnet build OpenStrata2D.sln -c Release
dotnet test OpenStrata2D.sln -c Release
dotnet run --project src/Geo2D.App -c Release
```

Building from a clone compiles the C# interface only. **OpenSees** 3.8.x (Tcl edition, including `lib\tcl8.6\init.tcl`) and **Python 3.12** with **Gmsh** / **meshio** (for meshing) are not shipped in the source tree and must be installed separately. Prebuilt **Mohr–Coulomb** and **Hardening Soil** plugin DLLs are included under `plugins/`. Hardening Soil also needs MinGW / Intel runtime DLLs on the machine (next to the plugin, or `GEO2D_MINGW_BIN`). After these are in place, run:

```powershell
.\scripts\check_deps.ps1
```

Full steps are in [`docs/build-from-source.md`](./docs/build-from-source.md) (English) and [`docs/从源码构建.md`](./docs/从源码构建.md) (Chinese). A Windows installer can be built with the scripts described in [`INSTALL.md`](./INSTALL.md). The installer is intended to bundle a self-contained .NET runtime and the solver dependencies; those third-party components follow their own licenses, not the Apache-2.0 terms of this project's own code.

## Documentation

- User manual (English): [`docs/OpenStrata2D_User_Manual.md`](./docs/OpenStrata2D_User_Manual.md) (also available as PDF and CHM in `docs/`)
- User manual (Chinese): [`docs/OpenStrata2D用户说明书.md`](./docs/OpenStrata2D用户说明书.md)
- Build from source (English): [`docs/build-from-source.md`](./docs/build-from-source.md)
- Build from source (Chinese): [`docs/从源码构建.md`](./docs/从源码构建.md)
- Example cases: [`examples/`](./examples/)

## License

The project's own source code is licensed under **Apache-2.0**. See [`LICENSE`](./LICENSE), [`NOTICE`](./NOTICE), and [`THIRD_PARTY_NOTICES.md`](./THIRD_PARTY_NOTICES.md).

OpenSees, Gmsh, the Hardening Soil plugin, and other third-party components are subject to their **own** licenses. This repository does not relicense those components as Apache-2.0, and an installer or binary distribution that includes them must follow the corresponding upstream terms.

## Contact

Edward / Li Hao — [edwardhehe@foxmail.com](mailto:edwardhehe@foxmail.com)

---

# OpenStrata2D (中文)

OpenStrata2D 是面向**岩土与基坑工程**的**二维**有限元分析软件。桌面界面为 **WPF + .NET 8**，力学、渗流和模态分析由 **OpenSees**（Tcl 与 `OpenSees.exe`）求解。

公开仓库：[https://github.com/Edwardhehe/OpenStrata2D](https://github.com/Edwardhehe/OpenStrata2D)

**状态：** OpenStrata2D 目前处于 **preview（预览）** 阶段。在正式稳定版发布前，界面、文件格式和文档中的流程可能会调整。

- [功能](#功能)
- [界面与结果示意](#界面与结果示意)
- [构建与运行](#构建与运行)
- [文档](#文档)
- [许可](#许可)
- [联系](#联系)

## 功能

典型流程：几何建模 → 生成面 → 材料与属性 → 网格剖分 → 边界与荷载 → 施工阶段与分析工况 → 求解 → 后处理。

- **几何建模。** 可在视口中绘制直线、多段线、矩形、圆和弧，也可导入 **DXF**。闭合环可生成面，并可用已有线段分割。
- **网格剖分。** 使用 **Gmsh** 划分 1D（线）与 2D（面）网格，并支持边上与面上的尺寸控制。
- **材料与属性。** 目前土体本构包括**弹性**、**摩尔–库仑**和 **Hardening Soil**（需提供硬化土插件）。渗流可设置渗透系数。线上属性包括桁架与梁。
- **边界与荷载。** 力学约束（固定支座、滚轴等）、节点力、边压力和自重。渗流可设置节点水头、渗流面，以及分区水位或测压管线。
- **支护结构析取。** 可从所选几何线析取桁架、梁等构件；剖分后会按设定重新析取，以便与土体网格保持相应连接。
- **分析类型。** 静力分析、**施工阶段**分析（初始地应力；网格、约束与荷载的激活/钝化）、**强度折减（SRM）**边坡稳定、**稳态渗流**，以及**特征值（模态）**分析。
- **结果后处理。** 位移与应力云图；渗流总水头、孔压、水力坡降与达西流速；构件内力图；剖面；节点/单元查询；塑性区；阶段历程曲线；以及导出（含 PNG、表格和 VTU/PVD）。

界面语言可在中文与英文之间切换。

## 界面与结果示意

以下插图来自实际界面截图，已裁去不需公开的调试输出，仅保留建模视口、工具窗口和结果图。

![基坑轮廓几何](docs/readme-images/zh/geometry.png)

*主视口中的基坑轮廓几何。*

![带尺寸控制的二维网格](docs/readme-images/zh/mesh.png)

*按边尺寸控制生成的二维面网格（Gmsh）。*

![带支座与超载的剖分模型](docs/readme-images/zh/mesh-loads.png)

*两层土网格，含底部与侧向约束、自重以及地表超载。*

![Hardening Soil 材料对话框](docs/readme-images/zh/material-hs.png)

*Hardening Soil 材料参数，含渗流用的渗透性页。*

![施工阶段管理](docs/readme-images/zh/stages.png)

*施工阶段管理：初始地应力、阶段顺序，以及激活 / 钝化列表。*

![分析工况设为施工阶段](docs/readme-images/zh/analysis-staged.png)

*求解类型为施工阶段的分析工况。同一对话框中也可设置边坡稳定（SRM）和特征值选项。*

![后处理面板](docs/readme-images/zh/post.png)

*后处理面板：云图、内力、剖面、查询、塑性区、阶段曲线和导出。*

![后处理中的稳态渗流总水头云图](docs/readme-images/zh/seepage-head.png)

*OpenStrata2D 后处理画面：稳态渗流总水头云图（绕过止水帷幕的绕流）。*

## 构建与运行

OpenStrata2D 运行于 **Windows**（x64），需要 **.NET 8**。

用 **Visual Studio 2022**（工作负载「**.NET 桌面开发**」，并安装 .NET 8 SDK）打开根目录 **`OpenStrata2D.sln`**，启动项目为 `src/Geo2D.App`。

```powershell
dotnet build OpenStrata2D.sln -c Release
dotnet test OpenStrata2D.sln -c Release
dotnet run --project src/Geo2D.App -c Release
```

从仓库克隆后的编译只覆盖 C# 界面。**OpenSees** 3.8.x（Tcl 版，需含 `lib\tcl8.6\init.tcl`）以及用于剖分的 **Python 3.12**（**Gmsh** / **meshio**）不随源码树提供，需要另行安装。仓库在 `plugins/` 下已包含预编译的**摩尔–库仑**和 **Hardening Soil** 插件 DLL。硬化土在运行时还需要本机提供 MinGW / Intel 运行库（放在插件同目录，或设置 `GEO2D_MINGW_BIN`）。放置完成后可执行：

```powershell
.\scripts\check_deps.ps1
```

完整步骤见 [`docs/build-from-source.md`](./docs/build-from-source.md)（英文）和 [`docs/从源码构建.md`](./docs/从源码构建.md)（中文）。Windows 安装包的构建说明见 [`INSTALL.md`](./INSTALL.md)。安装包会打包自包含的 .NET 运行时及求解依赖；这些第三方组件遵循各自的许可，而不是本项目自有代码的 Apache-2.0。

## 文档

- 英文用户手册：[`docs/OpenStrata2D_User_Manual.md`](./docs/OpenStrata2D_User_Manual.md)（`docs/` 下同时提供 PDF 与 CHM）
- 中文用户说明书：[`docs/OpenStrata2D用户说明书.md`](./docs/OpenStrata2D用户说明书.md)
- 从源码构建（英文）：[`docs/build-from-source.md`](./docs/build-from-source.md)
- 从源码构建（中文）：[`docs/从源码构建.md`](./docs/从源码构建.md)
- 算例：[`examples/`](./examples/)

## 许可

本项目的自有源代码以 **Apache-2.0** 许可。详见 [`LICENSE`](./LICENSE)、[`NOTICE`](./NOTICE) 与 [`THIRD_PARTY_NOTICES.md`](./THIRD_PARTY_NOTICES.md)。

OpenSees、Gmsh、硬化土插件以及其他第三方组件适用其**各自**的许可证。本仓库不会将这些组件改授为 Apache-2.0；若安装包或二进制发行中包含它们，须遵守相应的上游条款。

## 联系

Edward / 李豪 — [edwardhehe@foxmail.com](mailto:edwardhehe@foxmail.com)
