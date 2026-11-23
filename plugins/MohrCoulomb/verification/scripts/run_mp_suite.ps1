param(
  [string]$OutCsvDir = ""
)
$ErrorActionPreference = "Stop"
$Here = Split-Path -Parent $MyInvocation.MyCommand.Path
$Ver = Split-Path -Parent $Here
$Plugin = Split-Path -Parent $Ver
$Cpp = Join-Path $Plugin "cpp"
$Drv = Join-Path $Ver "drivers"
$Build = Join-Path $Ver "build"
$MpOut = if ($OutCsvDir) { $OutCsvDir } else { Join-Path $Ver "results\mp" }
$LogDir = Join-Path $Ver "logs"
New-Item -ItemType Directory -Force -Path $Build,$MpOut,$LogDir | Out-Null

foreach ($b in @("C:\msys64\ucrt64\bin","C:\msys64\mingw64\bin")) {
  if (Test-Path $b) { $env:PATH = "$b;$env:PATH" }
}
$CC = (Get-Command gcc -ErrorAction SilentlyContinue).Source
if (-not $CC) { throw "gcc not found" }
Write-Host "CC=$CC"

Push-Location $Build
try {
  & $CC -O2 -std=c11 "-I$Cpp" -c (Join-Path $Cpp "MohrCoulomb_core.c") -o MohrCoulomb_core.o
  if ($LASTEXITCODE -ne 0) { throw "core compile failed" }
  & $CC -O2 -std=c11 "-I$Cpp" -c (Join-Path $Drv "mc_mp_suite.c") -o mc_mp_suite.o
  if ($LASTEXITCODE -ne 0) { throw "suite compile failed" }
  & $CC -O2 -o mc_mp_suite.exe mc_mp_suite.o MohrCoulomb_core.o -lm
  if ($LASTEXITCODE -ne 0) { throw "link failed" }
  Write-Host "OK: $Build\mc_mp_suite.exe"
  $log = Join-Path $LogDir "mp_suite.log"
  & ".\mc_mp_suite.exe" $MpOut 2>&1 | Tee-Object -FilePath $log
  if ($LASTEXITCODE -ne 0) { Write-Warning "suite exit=$LASTEXITCODE (see $log)" }
  Write-Host "CSV -> $MpOut"
  Write-Host "LOG -> $log"
}
finally { Pop-Location }
