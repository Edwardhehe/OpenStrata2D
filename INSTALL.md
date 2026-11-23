# OpenStrata2D 安装与发布说明

> **开发者用 Visual Studio 打开**：双击根目录 `OpenStrata2D.sln`（需 VS2022 +「.NET 桌面开发」+ .NET 8；首次可用安装程序导入 `.vsconfig`）。详见 README 顶部说明。

> **0.3+ 零依赖**：安装包自带 OpenSees.exe、HardeningSoil.dll、Tcl 库（lib\tcl8.6）、便携 Python+gmsh（网格）、self-contained .NET。求解为 Tcl/OpenSees.exe，**不依赖**系统预装 OpenSees / Python / .NET；安装包**不再捆绑 OpenSeesPy**。

面向 Windows x64 终端用户的 **Inno Setup** 安装包流程。目标：双击 `OpenStrata2D-Setup-*.exe` 即可安装使用，无需预装 .NET 8 / OpenSees / Python。

## 产物位置

| 产物 | 路径 |
|------|------|
| 本地构建输出 | `dist\OpenStrata2D-Setup-<版本>.exe`（已 gitignore） |
| 额外发布目录 | 由 `-ReleaseDir` 或环境变量 `GEO2D_RELEASE_DIR` 指定；未指定时安装包只留在 `dist\` |
| 中间产物 | `artifacts\publish\`、`artifacts\runtime\`、`artifacts\solvers\`、`artifacts\tcl_lib\`（已 gitignore） |

版本号读取自 `src\Geo2D.App\Geo2D.App.csproj` 的 `<Version>`（不足三段时自动补 `.0`）。

---

## 最终用户：安装

双击 `OpenStrata2D-Setup-<版本>.exe`，按向导安装即可（默认 `%ProgramFiles%\OpenStrata2D`）。

## 最终用户：升级（覆盖安装）

**不需要先卸载旧版。**

1. 下载新的 `OpenStrata2D-Setup-<新版本>.exe`
2. 双击运行；若 OpenStrata2D.exe 正在运行，安装程序会提示关闭后再继续
3. 保持安装到**同一目录**（默认会沿用上次路径）→ 即完成覆盖升级
4. 开始菜单快捷方式仍只显示产品名 OpenStrata2D；版本号显示在卸载项（`UninstallDisplayName`）

**用户工程与文档不会被删：** 工程文件（如你自选目录下的 `project.db` 及分析输出）在安装目录之外；界面语言偏好在 `%AppData%\Geo2D\`。升级只替换 `{app}` 内的程序与便携运行时。

静默安装示例：

```powershell
.\dist\OpenStrata2D-Setup-0.1.0.exe /VERYSILENT /DIR="$env:TEMP\Geo2D-install-test" /NORESTART
```

安装目录请用临时路径，不要装到正在开发的仓库路径上。

---

## 开发者：一键构建

前提：

1. 已安装 [.NET SDK](https://dotnet.microsoft.com/)（可 `dotnet publish`）
2. 已安装 [Inno Setup 6](https://jrsoftware.org/isinfo.php)（`winget install --id JRSoftware.InnoSetup -e`）
3. 仓库根目录已有可用 `.venv`（含 `gmsh` / `meshio`；`requirements.txt` 只有这两项，产品求解不使用 OpenSeesPy）

```powershell
# 在仓库根目录执行
.\scripts\build_installer.ps1
```

可选参数：

- `-SkipPublish`：跳过 `dotnet publish`，复用已有 `artifacts\publish`
- `-SkipRuntimeStage`：跳过 Python 暂存，复用已有 `artifacts\runtime`
- `-SkipSign`：即使配置了签名证书也跳过签名
- `-ReleaseDir <路径>`：覆盖目标发布目录
- `-SignThumbprint <指纹>` / `-SignToolPath <signtool.exe>`：临时指定签名参数

### 发新版本（开发者发版步骤）

1. 修改 `src\Geo2D.App\Geo2D.App.csproj` 中的 `<Version>`（例如 `0.1` → `0.2`）
2. 运行 `.\scripts\build_installer.ps1`（有证书则自动签；无证书则跳过签名）
3. 将 `dist\OpenStrata2D-Setup-<版本>.exe` 拷到发布目录（指定 `-ReleaseDir` 或设置 `GEO2D_RELEASE_DIR` 时，脚本会自动复制）
4. 把新 Setup 发给用户；用户按上文「覆盖安装」升级即可

**切勿更改** `installer\Geo2D.iss` 里的 `AppId` GUID。同一 AppId + 更高/新版本号 = Inno 识别为同一应用并覆盖升级。

---

## 代码签名（Authenticode）

### 本机摸底结论（构建管线侧）

正式对外发布、减轻 SmartScreen「未知发布者」提示，需要 **正规 OV/EV 代码签名证书**（向 CA 购买，含私钥，EKU = Code Signing）。  
**自签名证书对 SmartScreen 几乎无用**，不要当作正式发布手段。

构建脚本**默认不强制签名**：未配置证书时自动跳过；有证书且未加 `-SkipSign` 时会对：

1. `artifacts\publish\OpenStrata2D.exe`（打进安装包之前）
2. `dist\OpenStrata2D-Setup-<版本>.exe`

依次调用 SignTool（SHA256 + DigiCert 时间戳）。

### 启用签名（有正规证书时）

1. 将证书导入「当前用户」或「本地计算机」的「个人」存储，并确认有私钥
2. 记下证书指纹（PowerShell）：

```powershell
Get-ChildItem Cert:\CurrentUser\My, Cert:\LocalMachine\My |
  Where-Object { $_.HasPrivateKey } |
  Format-List Subject, Thumbprint, NotAfter, EnhancedKeyUsageList
```

3. 任选一种方式后构建：

```powershell
# 方式 A：环境变量（推荐）
$env:GEO2D_SIGN_THUMBPRINT = "你的40位十六进制指纹"
# 兼容别名：
# $env:GEO2D_SIGN_CERT = "同样填指纹"

.\scripts\build_installer.ps1

# 方式 B：参数
.\scripts\build_installer.ps1 -SignThumbprint "你的指纹"
```

需要 Windows SDK / ClickOnce 自带的 `signtool.exe`（脚本会自动查找常见路径）。

也可在 `dotnet publish` 时额外使用 `/p:CertificateThumbprint=...`（本脚本当前走 SignTool 后处理，效果等价于对主程序签名）。

### 仅本机开发测试的自签名（可选，非正式发布）

仅用于本机验证「签名管线是否通」，**不要把自签名 Setup 当正式分发**：

```powershell
# 生成自签名代码签名证书（示例）
$cert = New-SelfSignedCertificate `
  -Type CodeSigningCert `
  -Subject "CN=OpenStrata2D Dev Test" `
  -CertStoreLocation Cert:\CurrentUser\My `
  -NotAfter (Get-Date).AddYears(1)

$env:GEO2D_SIGN_THUMBPRINT = $cert.Thumbprint
.\scripts\build_installer.ps1
```

本机若要信任该签名，还需把证书导入「受信任的根」或「受信任的发布者」（仅测试机）。对外用户仍会看到 SmartScreen 警告。

---

## 安装包内容

- `OpenStrata2D.exe` 及自包含 .NET 运行时（`win-x64`）
- `{app}\.venv\`：便携虚拟环境（便携 Python 加 gmsh / meshio，供网格使用；打包时删除 OpenSeesPy）
- `{app}\python-runtime\`：Python 3.12 解释器；安装结束时重写 `.venv\pyvenv.cfg` 的 `home=`
- 开始菜单快捷方式；可选桌面快捷方式；标准卸载

应用通过 `PythonRunner.FindPython` 从安装目录相对 `.venv\Scripts\python.exe` 定位解释器；也可手动设环境变量 `GEO2D_PYTHON`。

---

## 源文件（已入库）

```
installer\Geo2D.iss
installer\Languages\ChineseSimplified.isl
scripts\build_installer.ps1
INSTALL.md
```

**不要**把 `Setup.exe`、`artifacts\`、`dist\` 提交进 git。

### Inno 升级相关要点（`Geo2D.iss`）

| 项 | 说明 |
|----|------|
| `AppId` | 固定 GUID `A8F3C2E1-9B4D-4F6A-8C1E-2D7B5A0E9F31`，发版勿改 |
| `AppVersion` / `UninstallDisplayName` | 显示新版本号 |
| `UsePreviousAppDir` | 升级沿用上次目录 |
| `CloseApplications` | 运行中则提示关闭 |
| 用户数据 | 工程在安装目录外；不删 `%AppData%\Geo2D` |

---

## 已知限制 / 后续

- **自动检查更新**：未做完整在线更新通道。当前靠手动下载新 Setup 覆盖安装；后续可考虑「关于」对话框显示版本号 + 打开下载页（仍非强制在线更新）。
- 精简 `.venv`（去掉缓存/测试包以缩小体积）可另做。


## Solver backends (M5)

Default compute kernels use OpenSees.exe:

- 将 `GEO2D_MECH_BACKEND` 设为 `openseespy` 会报错：该后端已移除，求解只使用自带 OpenSees.exe。
- 将 `GEO2D_SEEPAGE_BACKEND` 设为 `python` 会报错：该后端已移除，求解只使用自带 OpenSees.exe。
- `GEO2D_OPENSEES_EXE` optional absolute path to OpenSees 3.8.x.
