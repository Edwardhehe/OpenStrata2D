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

function Invoke-Checked([string]$Exe, [string[]]$Args, [string]$Label) {
  & $Exe @Args
  if ($LASTEXITCODE -ne 0) { throw "$Label failed (exit=$LASTEXITCODE)" }
}

$FC = Find-Exe @("gfortran", "ifx", "ifort")
$CC = Find-Exe @("gcc", "clang")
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

$isIntel = $FC -match "ifx|ifort"
Write-Host "FC=$FC"
$FFLAGS = if ($isIntel) { @("/O2", "/free") } else { @("-O2", "-ffree-line-length-none") }
$FCompileFlag = if ($isIntel) { "/c" } else { "-c" }

Write-Host "[1/3] Compile Fortran vendor + C API"
Invoke-Checked $FC ($FFLAGS + @($FCompileFlag, (Join-Path $Root "vendor\numgeo-hs-bricks\precision_.f90"))) "precision_.f90"
Invoke-Checked $FC ($FFLAGS + @($FCompileFlag, (Join-Path $Root "vendor\numgeo-hs-bricks\compatibility_numgeo_.f90"))) "compatibility_numgeo_.f90"
Invoke-Checked $FC ($FFLAGS + @($FCompileFlag, (Join-Path $Root "vendor\numgeo-hs-bricks\numgeo_hardening_soil_MN_bricks_.f90"))) "numgeo_hardening_soil_MN_bricks_.f90"
Invoke-Checked $FC ($FFLAGS + @($FCompileFlag, (Join-Path $Root "fortran\hs_c_api.f90"))) "hs_c_api.f90"

Write-Host "[2/3] Fortran unit smoke"
$fExt = if ($isIntel) { ".obj" } else { ".o" }
if ($isIntel) {
  Invoke-Checked $FC ($FFLAGS + @("/Fe:smoke_hs_integrate.exe", "precision_$fExt", "compatibility_numgeo_$fExt", "numgeo_hardening_soil_MN_bricks_$fExt", (Join-Path $Root "smoke\smoke_hs_integrate.f90"))) "smoke_hs_integrate link"
} else {
  Invoke-Checked $FC ($FFLAGS + @("-o", "smoke_hs_integrate.exe", "precision_.o", "compatibility_numgeo_.o", "numgeo_hardening_soil_MN_bricks_.o", (Join-Path $Root "smoke\smoke_hs_integrate.f90"))) "smoke_hs_integrate link"
}
Invoke-Checked ".\smoke_hs_integrate.exe" @() "Fortran smoke"

if (-not $CXX -or -not $CC -or $isIntel) {
  Write-Host "[3/3] SKIP DLL link (requires MinGW gfortran + gcc + g++). Fortran smoke OK."
  exit 0
}

Write-Host "[3/3] Shared HardeningSoil.dll"
$CppDir = Join-Path $Root "cpp"
$CXXFLAGS = @("-O2", "-std=c++17", "-I$CppDir")
Invoke-Checked $CXX ($CXXFLAGS + @("-c", (Join-Path $CppDir "HardeningSoil.cpp"))) "HardeningSoil.cpp"
Invoke-Checked $CXX ($CXXFLAGS + @("-c", (Join-Path $CppDir "OPS_HardeningSoil.cpp"))) "OPS_HardeningSoil.cpp"
Invoke-Checked $CXX ($CXXFLAGS + @("-c", (Join-Path $CppDir "hs_driver_api.cpp"))) "hs_driver_api.cpp"
# OpenSees.exe Tcl C matObject plugin (WrapperNDMaterial PlaneStrain)
Invoke-Checked $CC @("-O2", "-I$CppDir", "-c", (Join-Path $CppDir "hs_ops_globals.c"), "-o", "hs_ops_globals.o") "hs_ops_globals.c"
Invoke-Checked $CC @("-O2", "-I$CppDir", "-c", (Join-Path $CppDir "HardeningSoil_mat.c"), "-o", "HardeningSoil_mat.o") "HardeningSoil_mat.c"
Invoke-Checked $FC ($FFLAGS + @(
  "-shared", "-o", "HardeningSoil.dll",
  "HardeningSoil.o", "OPS_HardeningSoil.o", "hs_driver_api.o", "hs_ops_globals.o", "HardeningSoil_mat.o",
  "precision_.o", "compatibility_numgeo_.o", "numgeo_hardening_soil_MN_bricks_.o", "hs_c_api.o",
  "-static-libgfortran", "-static-libstdc++", "-static-libgcc",
  "-Wl,-Bstatic", "-lquadmath", "-lwinpthread", "-Wl,-Bdynamic",
  "-lstdc++", "-lm"
)) "HardeningSoil.dll link"
Write-Host "OK: $(Join-Path $OutDir 'HardeningSoil.dll')"

if (-not $SkipCppSmoke) {
  Invoke-Checked $CXX ($CXXFLAGS + @(
    "-o", "smoke_cpp_integrate.exe", (Join-Path $CppDir "smoke_cpp_integrate.cpp"),
    "HardeningSoil.o",
    "precision_.o", "compatibility_numgeo_.o", "numgeo_hardening_soil_MN_bricks_.o", "hs_c_api.o",
    "-lgfortran", "-lquadmath", "-lm"
  )) "smoke_cpp_integrate link"
  Invoke-Checked ".\smoke_cpp_integrate.exe" @() "C++ smoke"
}

