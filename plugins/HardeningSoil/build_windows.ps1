# Build HardeningSoil plugin on Windows.
# Needs: gfortran (MSYS2/MinGW or Intel ifx) + MSVC (cl) or g++.
# PowerShell: do NOT use && — call this script as a whole.
param(
  [string]$OutDir = "",
  [switch]$SkipCppSmoke
)
$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $MyInvocation.MyCommand.Path
if (-not $OutDir) { $OutDir = Join-Path $Root "build\windows" }
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
Set-Location $OutDir

function Find-Exe($names) {
  foreach ($n in $names) {
    $c = Get-Command $n -ErrorAction SilentlyContinue
    if ($c) { return $c.Source }
  }
  return $null
}

$FC = Find-Exe @("gfortran", "ifx", "ifort")
$CXX = Find-Exe @("g++", "clang++")
# Prefer MSVC if VsDevCmd available and no g++
if (-not $CXX) {
  $vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
  if (Test-Path $vswhere) {
    $vs = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
    if ($vs) {
      Write-Host "MSVC found at $vs — open 'x64 Native Tools' and re-run, or install MSYS2 g++/gfortran."
    }
  }
}

if (-not $FC) {
  Write-Host @"
ERROR: No Fortran compiler (gfortran/ifx/ifort) on PATH.
Install one of:
  - MSYS2: pacman -S mingw-w64-ucrt-x86_64-gcc-fortran mingw-w64-ucrt-x86_64-gcc
    then add C:\msys64\ucrt64\bin to PATH
  - Intel oneAPI HPC Toolkit (ifx)
Vendor Fortran sources are already under plugins\HardeningSoil\vendor.
Skeleton C++ sources are under plugins\HardeningSoil\cpp.
"@
  exit 2
}

Write-Host "FC=$FC"
$FFLAGS = @("-O2", "-ffree-line-length-none")
if ($FC -match "ifx|ifort") { $FFLAGS = @("/O2", "/free") }

Write-Host "[1/3] Compile Fortran vendor + C API"
& $FC @FFLAGS -c (Join-Path $Root "vendor\numgeo-hs-bricks\precision_.f90")
& $FC @FFLAGS -c (Join-Path $Root "vendor\numgeo-hs-bricks\compatibility_numgeo_.f90")
& $FC @FFLAGS -c (Join-Path $Root "vendor\numgeo-hs-bricks\numgeo_hardening_soil_MN_bricks_.f90")
& $FC @FFLAGS -c (Join-Path $Root "fortran\hs_c_api.f90")

Write-Host "[2/3] Fortran unit smoke"
& $FC @FFLAGS -o smoke_hs_integrate.exe `
  precision_.o compatibility_numgeo_.o numgeo_hardening_soil_MN_bricks_.o `
  (Join-Path $Root "smoke\smoke_hs_integrate.f90")
.\smoke_hs_integrate.exe
if ($LASTEXITCODE -ne 0) { throw "Fortran smoke failed" }

if (-not $CXX) {
  Write-Host "[3/3] SKIP C++ (no g++/clang++). Fortran smoke OK. Install MinGW g++ to build HardeningSoil.dll"
  exit 0
}

Write-Host "[3/3] Shared HardeningSoil.dll"
$CXXFLAGS = @("-O2", "-std=c++17", "-I$(Join-Path $Root 'cpp')", "-I$(Join-Path $Root 'fortran')")
& $CXX @CXXFLAGS -c (Join-Path $Root "cpp\HardeningSoil.cpp")
& $CXX @CXXFLAGS -c (Join-Path $Root "cpp\OPS_HardeningSoil.cpp")
& $CXX @CXXFLAGS -c (Join-Path $Root "cpp\hs_driver_api.cpp")
# OpenSees.exe Tcl C matObject plugin (WrapperNDMaterial PlaneStrain)
& gcc -O2 -I$(Join-Path $Root 'cpp') -c (Join-Path $Root "cpp\hs_ops_globals.c") -o hs_ops_globals.o
& gcc -O2 -I$(Join-Path $Root 'cpp') -c (Join-Path $Root "cpp\HardeningSoil_mat.c") -o HardeningSoil_mat.o
& $FC @FFLAGS -shared -o HardeningSoil.dll `
  HardeningSoil.o OPS_HardeningSoil.o hs_driver_api.o hs_ops_globals.o HardeningSoil_mat.o `
  precision_.o compatibility_numgeo_.o numgeo_hardening_soil_MN_bricks_.o hs_c_api.o `
  -lstdc++ -lm
Write-Host "OK: $(Join-Path $OutDir 'HardeningSoil.dll')"

if (-not $SkipCppSmoke) {
  & $CXX @CXXFLAGS -o smoke_cpp_integrate.exe (Join-Path $Root "cpp\smoke_cpp_integrate.cpp") `
    HardeningSoil.o `
    precision_.o compatibility_numgeo_.o numgeo_hardening_soil_MN_bricks_.o hs_c_api.o `
    -lgfortran -lquadmath -lm
  .\smoke_cpp_integrate.exe
  if ($LASTEXITCODE -ne 0) { throw "C++ smoke failed" }
}

