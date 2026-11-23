# 检查从源码编译、剖分、求解所需的外部依赖。退出码 0 表示界面可编译且求解运行库齐全。
$ErrorActionPreference = "Continue"
$root = Split-Path $PSScriptRoot -Parent
$missing = 0

function Report([string]$name, [bool]$ok, [string]$detail) {
    if ($ok) { Write-Host "OK    $name  $detail" }
    else { Write-Host "MISS  $name  $detail"; $script:missing++ }
}

$dotnet = Get-Command dotnet -ErrorAction SilentlyContinue
Report ".NET SDK" ([bool]$dotnet) $(if ($dotnet) { (& dotnet --version) } else { "安装 .NET 8 SDK 后执行 dotnet build OpenStrata2D.sln" })

$py = $env:GEO2D_PYTHON
if (-not ($py -and (Test-Path -LiteralPath $py))) {
    $py = Join-Path $root ".venv\Scripts\python.exe"
}
$pyOk = $py -and (Test-Path -LiteralPath $py)
Report "Python" $pyOk $(if ($pyOk) { $py } else { "在仓库根创建 .venv，或设置 GEO2D_PYTHON" })
if ($pyOk) {
    $gmsh = & $py -c "import gmsh; print(gmsh.__version__)" 2>$null
    Report "gmsh" ($LASTEXITCODE -eq 0) $(if ($LASTEXITCODE -eq 0) { $gmsh } else { "pip install gmsh" })
}

$os = $env:GEO2D_OPENSEES_EXE
if (-not ($os -and (Test-Path -LiteralPath $os))) {
    $osCands = @(
        (Join-Path $root "artifacts\solvers\OpenSees.exe"),
        "C:\OpenSees\OpenSees3.8.0\bin\OpenSees.exe",
        (Join-Path $env:USERPROFILE "OpenSees\OpenSees3.8.0\bin\OpenSees.exe")
    )
    $whereOs = Get-Command OpenSees.exe -ErrorAction SilentlyContinue
    if ($whereOs) { $osCands += $whereOs.Source }
    $os = $osCands | Where-Object { $_ -and (Test-Path -LiteralPath $_) } | Select-Object -First 1
}
$osOk = $os -and (Test-Path -LiteralPath $os)
Report "OpenSees.exe" $osOk $(if ($osOk) { $os } else { "设置 GEO2D_OPENSEES_EXE 为 OpenSees 3.8.x 的 bin\OpenSees.exe" })
if ($osOk) {
    $init = Join-Path (Split-Path (Split-Path $os -Parent) -Parent) "lib\tcl8.6\init.tcl"
    Report "init.tcl" (Test-Path -LiteralPath $init) $(if (Test-Path -LiteralPath $init) { $init } else { "OpenSees 安装目录需要 lib\tcl8.6\init.tcl" })
}

$mc = $env:GEO2D_MC_PLUGIN
if ($mc -and -not $mc.ToLowerInvariant().EndsWith(".dll")) { $mc = Join-Path $mc "MohrCoulomb.dll" }
if (-not ($mc -and (Test-Path -LiteralPath $mc))) {
    $mc = Join-Path $root "plugins\MohrCoulomb\build\windows\MohrCoulomb.dll"
}
$mcOk = $mc -and (Test-Path -LiteralPath $mc)
Report "MohrCoulomb.dll" $mcOk $(if ($mcOk) { $mc } else { "放入 plugins\MohrCoulomb\build\windows\ ，或设置 GEO2D_MC_PLUGIN。源码与构建脚本在 plugins\MohrCoulomb\" })

$hs = $env:GEO2D_HS_PLUGIN
if ($hs -and -not $hs.ToLowerInvariant().EndsWith(".dll")) { $hs = Join-Path $hs "HardeningSoil.dll" }
if (-not ($hs -and (Test-Path -LiteralPath $hs))) {
    $hs = Join-Path $root "plugins\HardeningSoil\build\windows\HardeningSoil.dll"
}
if (-not (Test-Path -LiteralPath $hs)) {
    $hs = Join-Path $root "artifacts\solvers\HardeningSoil.dll"
}
$hsOk = Test-Path -LiteralPath $hs
Report "HardeningSoil.dll" $hsOk $(if ($hsOk) { $hs } else { "放入 plugins\HardeningSoil\build\windows\ ，或设置 GEO2D_HS_PLUGIN。源码与构建脚本在 plugins\HardeningSoil\" })
if ($hsOk) {
    $bin = Split-Path $hs -Parent
    foreach ($dll in @("libgfortran-5.dll","libstdc++-6.dll","libgcc_s_seh-1.dll","libwinpthread-1.dll","libquadmath-0.dll","libiomp5md.dll")) {
        $p = Join-Path $bin $dll
        if (-not (Test-Path -LiteralPath $p) -and $osOk) { $p = Join-Path (Split-Path $os -Parent) $dll }
        Report $dll (Test-Path -LiteralPath $p) $(if (Test-Path -LiteralPath $p) { $p } else { "与 HardeningSoil.dll 放在同一目录" })
    }
}

if ($missing -gt 0) { Write-Host "缺少 $missing 项。说明见 docs/从源码构建.md"; exit 1 }
Write-Host "依赖齐全。接着：dotnet build OpenStrata2D.sln -c Release"
exit 0
