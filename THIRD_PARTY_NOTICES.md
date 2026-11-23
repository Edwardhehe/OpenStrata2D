# 第三方声明（THIRD_PARTY_NOTICES）

本软件**自有主体部分**的许可见仓库根目录 [`LICENSE`](./LICENSE)（**Apache License 2.0**；Copyright © 2026 Edward / 李豪）。

**开源范围说明（重要）：**

- 产品自有代码按 Apache-2.0 授权。
- 本文件**仅作第三方组件声明与义务提示**；主体开源**不等于**必须公开推送远程，也不授予超出各组件原许可之外的权利。仓库仍可保持私有。

下列条目为程序运行、构建或安装包中可能涉及的**第三方**依赖及其许可与义务摘要。专名保留英文。

---

## NuGet / .NET 库

### HelixToolkit.Wpf 3.1.2

| 项 | 内容 |
| --- | --- |
| **用途** | WPF 三维/视口可视化（HelixToolkit） |
| **许可证** | MIT |
| **义务摘要** | 再分发须保留版权与许可声明；按「原样」提供，无担保。 |

### CommunityToolkit.Mvvm 8.4.2

| 项 | 内容 |
| --- | --- |
| **用途** | MVVM 源生成器与可观察属性等 |
| **许可证** | MIT |
| **义务摘要** | 再分发须保留版权与许可声明；按「原样」提供，无担保。 |

### Microsoft.Data.Sqlite 10.0.12

| 项 | 内容 |
| --- | --- |
| **用途** | 工程数据库访问（ADO.NET SQLite 提供程序） |
| **许可证** | Apache-2.0 |
| **义务摘要** | 遵守 Apache-2.0（含 NOTICE 保留等）；底层 **SQLite** 引擎为公有领域（public domain），见 https://www.sqlite.org/copyright.html 。 |

### netDxf 2023.11.10

| 项 | 内容 |
| --- | --- |
| **用途** | DXF 读写 |
| **许可证** | MIT |
| **义务摘要** | 再分发须保留版权与许可声明；按「原样」提供，无担保。 |

### System.Text.Encoding.CodePages 8.0.0

| 项 | 内容 |
| --- | --- |
| **用途** | 补充代码页编码（如部分本地化/遗留文本） |
| **许可证** | MIT（随 .NET / NuGet 包声明） |
| **义务摘要** | 再分发须保留版权与许可声明。 |

---

## Python / 网格 / 求解相关

### meshio

| 项 | 内容 |
| --- | --- |
| **用途** | 仍列在 `requirements.txt`；当前剖分脚本只调用 Gmsh 写 `msh`，仓库 Python 源码不 `import meshio`，网格由 C# 的 `GmshMeshReader` 读取 |
| **许可证** | MIT |
| **义务摘要** | 再分发须保留版权与许可声明；按「原样」提供，无担保。 |

### gmsh

| 项 | 内容 |
| --- | --- |
| **用途** | 网格划分；便携环境或安装包中**可能捆绑**可执行文件/库 |
| **许可证** | GPLv2+（Gmsh） |
| **义务摘要** | 若再分发含 Gmsh 二进制或其衍生作品，须履行 GPL（含提供对应源码等）。**本 NOTICE 不授予任何额外权利**；是否捆绑、如何分发以实现合规，属发布策略范畴（审计项 1/2），不以本文件代替合规方案。官网：https://gmsh.info/ |

### OpenSees

| 项 | 内容 |
| --- | --- |
| **用途** | 有限元求解后端；仓库 `third_party/OpenSees` 及安装包可能含相关二进制 |
| **许可证** | UC Regents COPYRIGHT（**非 OSI** 开源许可） |
| **义务摘要** | 再分发受加州大学董事会版权条款严格限制（教育/研究非商业、或内部使用等；商业产品纳入须另行取得授权）。版权全文以 OpenSees 上游 `COPYRIGHT` 为准（官方站点可查）。本仓库的 `.gitignore` 忽略整个 `third_party/`，克隆下来不包含 `third_party/OpenSees/COPYRIGHT`。**本 NOTICE 不授予再分发权。** |

### HardeningSoil / numgeo-hardening-soil-bricks

| 项 | 内容 |
| --- | --- |
| **用途** | Hardening Soil 类本构插件源码（`plugins/HardeningSoil/vendor/`） |
| **许可证** | BSD-3-Clause（Jan Macháček, Leonardo Cocco, Marcin Cudny 等） |
| **义务摘要** | 保留版权与条件声明；**禁止**用版权持有人或贡献者姓名为衍生产品背书。全文见 [`plugins/HardeningSoil/vendor/LICENSE`](./plugins/HardeningSoil/vendor/LICENSE)。上游：https://github.com/j-machacek/numgeo-hardening-soil-bricks |

### MinGW / gfortran 运行库

| 项 | 内容 |
| --- | --- |
| **用途** | Fortran 插件等本地编译产物运行时可能依赖的 MinGW/GCC 运行库 |
| **许可证** | GPL，并通常适用 **GCC Runtime Library Exception** |
| **义务摘要** | 独立再分发运行库时需对照所用 MinGW/GCC 版本的许可证与 Runtime Exception 文本；与插件目标文件链接时一般依赖该例外。 |

### libiomp5md.dll（Intel OpenMP）

| 项 | 内容 |
| --- | --- |
| **用途** | 部分本机构建/依赖可能带入的 Intel OpenMP 运行时 |
| **许可证** | Intel 可再分发条款（redist） |
| **义务摘要** | 再分发前请对照所用 Intel 运行时包的 **redist** / EULA 列表与条件；本 NOTICE 不扩大 Intel 所授权利。 |

---

## 运行时与安装器

### .NET 8

| 项 | 内容 |
| --- | --- |
| **用途** | 应用程序运行时（WPF / net8.0-windows） |
| **许可证** | MIT（.NET 运行时与多数库）及配套第三方声明 |
| **义务摘要** | 遵循微软 .NET 许可与附带第三方通知；见 https://dotnet.microsoft.com/ |

### Python（embed / 便携解释器）

| 项 | 内容 |
| --- | --- |
| **用途** | 脚本与网格等辅助流程；安装包或便携环境可能含嵌入式 Python |
| **许可证** | PSF License Agreement（Python Software Foundation） |
| **义务摘要** | 保留 PSF 版权与许可声明；再分发嵌入式 Python 时遵守 PSF 许可及所含第三方组件要求。 |

### Tcl

| 项 | 内容 |
| --- | --- |
| **用途** | OpenSees Tcl 解释器侧脚本/接口 |
| **许可证** | Tcl/Tk License（BSD 风格） |
| **义务摘要** | 保留版权与许可声明；按各发行版附带许可再分发。 |

### Inno Setup

| 项 | 内容 |
| --- | --- |
| **用途** | Windows 安装包制作（`installer/Geo2D.iss`） |
| **许可证** | Inno Setup License（免费使用；需保留信用声明） |
| **义务摘要** | 安装程序中保留对 Inno Setup 的信用声明（credit）。官网：https://jrsoftware.org/isinfo.php |

---

## 声明

- 上表版本号以本仓库当前依赖声明为准；升级依赖后应同步复核本文件。
- 各第三方软件的完整许可文本以其上游仓库、NuGet / PyPI 包或官方文档为准。
- **本 NOTICE 不授予额外权利**，亦不构成法律意见。
