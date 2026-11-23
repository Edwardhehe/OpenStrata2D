$ErrorActionPreference = "Stop"
$Here = Split-Path -Parent $MyInvocation.MyCommand.Path
$Ver = Split-Path -Parent $Here
$Repo = (Resolve-Path (Join-Path $Ver "..\..\..")).Path
$Solvers = Join-Path $Repo "artifacts\solvers"
$Exe = Join-Path $Solvers "OpenSees.exe"
$Dll = Join-Path $Solvers "MohrCoulomb.dll"
$TclSrc = Join-Path $Ver "drivers\ps_fe_cd.tcl"
$FeOut = Join-Path $Ver "results\fe"
$LogDir = Join-Path $Ver "logs"
New-Item -ItemType Directory -Force -Path $FeOut,$LogDir | Out-Null
if (-not (Test-Path $Exe)) { throw "OpenSees.exe missing: $Exe" }
if (-not (Test-Path $Dll)) { throw "MohrCoulomb.dll missing: $Dll" }

# OpenSees on this machine fails to open Tcl under non-ASCII repo paths; run from solvers with ASCII names.
$csvName = "ps_fe_cd_curve.csv"
$tclText = Get-Content $TclSrc -Raw -Encoding UTF8
$tclText2 = $tclText -replace 'set csvPath "results/fe/ps_fe_cd_curve.csv"', ("set csvPath `"$csvName`"")
$tmpTcl = Join-Path $Solvers "mc_ver_ps_fe_cd.tcl"
[System.IO.File]::WriteAllText($tmpTcl, $tclText2, [System.Text.UTF8Encoding]::new($false))

$log = Join-Path $LogDir "ps_fe_cd.log"
Push-Location $Solvers
try {
  cmd /c "OpenSees.exe mc_ver_ps_fe_cd.tcl 2>&1" | Tee-Object -FilePath $log
  if (Test-Path $csvName) {
    Copy-Item $csvName (Join-Path $FeOut $csvName) -Force
  }
  Write-Host "LOG -> $log"
  Write-Host "CSV -> $(Join-Path $FeOut $csvName)"
}
finally { Pop-Location }
