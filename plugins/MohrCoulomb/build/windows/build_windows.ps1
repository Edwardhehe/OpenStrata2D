# Build MohrCoulomb OpenSees nDMaterial plugin (C, PlaneStrain).
# Needs: gcc/g++ (MSYS2 MinGW). No Fortran.
# PowerShell: do NOT use && — call this script as a whole.
param(
  [string]$OutDir = "",
  [switch]$CopyToArtifacts
)
$ErrorActionPreference = "Stop"
$Here = Split-Path -Parent $MyInvocation.MyCommand.Path
$Root = Split-Path -Parent (Split-Path -Parent $Here)  # plugins/MohrCoulomb
if (-not $OutDir) { $OutDir = $Here }
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

function Find-Exe($names) {
  foreach ($n in $names) {
    $c = Get-Command $n -ErrorAction SilentlyContinue
    if ($c) { return $c.Source }
  }
  return $null
}

# Fallback MSYS2 paths appended after user PATH
$mingwBins = @(
  "C:\msys64\ucrt64\bin",
  "C:\msys64\mingw64\bin"
)
foreach ($b in $mingwBins) {
  if (Test-Path $b) { $env:PATH = "$env:PATH;$b" }
}

$CC = Find-Exe @("gcc", "clang")
if (-not $CC) {
  Write-Host @"
ERROR: No C compiler (gcc/clang) on PATH.
Install MSYS2: pacman -S mingw-w64-ucrt-x86_64-gcc
  then add C:\msys64\ucrt64\bin to PATH
"@
  exit 2
}

Write-Host "CC=$CC"
$Cpp = Join-Path $Root "cpp"
$CFLAGS = @("-O2", "-std=c11", "-I$Cpp")

Push-Location $OutDir
try {
  Write-Host "[1/2] Compile C sources"
  & $CC @CFLAGS -c (Join-Path $Cpp "mc_ops_globals.c") -o mc_ops_globals.o
  if ($LASTEXITCODE -ne 0) { throw "mc_ops_globals.c failed" }
  & $CC @CFLAGS -c (Join-Path $Cpp "MohrCoulomb_core.c") -o MohrCoulomb_core.o
  if ($LASTEXITCODE -ne 0) { throw "MohrCoulomb_core.c failed" }
  & $CC @CFLAGS -c (Join-Path $Cpp "MohrCoulomb_mat.c") -o MohrCoulomb_mat.o
  if ($LASTEXITCODE -ne 0) { throw "MohrCoulomb_mat.c failed" }

  Write-Host "[2/2] Link MohrCoulomb.dll"
  & $CC -shared -o MohrCoulomb.dll `
    mc_ops_globals.o MohrCoulomb_core.o MohrCoulomb_mat.o `
    -lm
  if ($LASTEXITCODE -ne 0) { throw "link failed" }

  $dll = Join-Path $OutDir "MohrCoulomb.dll"
  Write-Host "OK: $dll"
  Get-Item $dll | Format-List Name, Length, LastWriteTime

  if ($CopyToArtifacts) {
    $repo = Split-Path -Parent (Split-Path -Parent $Root)  # repository root
    $art = Join-Path $repo "artifacts\solvers"
    if (-not (Test-Path $art)) {
      throw "CopyToArtifacts target directory does not exist: $art"
    }
    Copy-Item $dll (Join-Path $art "MohrCoulomb.dll") -Force
    Write-Host "Copied -> $art\MohrCoulomb.dll"
  }
}
finally {
  Pop-Location
}