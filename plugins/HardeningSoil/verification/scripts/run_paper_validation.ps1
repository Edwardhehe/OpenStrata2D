# Re-run examples/hs_paper_validation and copy artifacts into verification/
$ErrorActionPreference = "Continue"
$Root = (Resolve-Path (Join-Path $PSScriptRoot "..\..\..\..")).Path
$Ver = Resolve-Path (Join-Path $PSScriptRoot "..")
$Py = Join-Path $Root ".venv\Scripts\python.exe"
if (-not (Test-Path -LiteralPath $Py)) { throw "missing venv python: $Py" }
$env:GEO2D_OPENSEES_EXE = Join-Path $Root "artifacts\solvers\OpenSees.exe"
$dllDir = Join-Path $Root "plugins\HardeningSoil\build\windows"
$ucrt = "C:\msys64\ucrt64\bin"
$env:PATH = "$dllDir;$ucrt;$env:PATH"
$log = Join-Path $Ver "logs\paper_validation.log"
Write-Host "ROOT=$Root"
Push-Location (Join-Path $Root "examples\hs_paper_validation")
try {
  $out = & $Py ".\run_all.py" 2>&1
  $out | Tee-Object -FilePath $log
  $code = $LASTEXITCODE
} finally { Pop-Location }
if ($code -ne 0) { Write-Warning "run_all.py exit $code"; exit $code }

$dst = Join-Path $Ver "results\paper"
New-Item -ItemType Directory -Force -Path $dst | Out-Null
Copy-Item -Force (Join-Path $Root "examples\hs_paper_validation\results\*") $dst
Copy-Item -Force (Join-Path $Root "examples\hs_paper_validation\VALIDATION.md") (Join-Path $dst "VALIDATION.md")
$fig = Join-Path $Ver "figures"
Get-ChildItem -LiteralPath $dst -Filter *.png | ForEach-Object {
  Copy-Item -Force $_.FullName (Join-Path $fig $_.Name)
}
Write-Host "Paper validation copied to $dst"
