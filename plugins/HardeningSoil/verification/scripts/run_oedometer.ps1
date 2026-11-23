# Re-run examples/hs_oedometer and docs/hs-oedometer artifacts into verification/
$ErrorActionPreference = "Stop"
$Root = (Resolve-Path (Join-Path $PSScriptRoot "..\..\..\..")).Path
$Ver = Resolve-Path (Join-Path $PSScriptRoot "..")
$Py = Join-Path $Root ".venv\Scripts\python.exe"
$env:GEO2D_OPENSEES_EXE = Join-Path $Root "artifacts\solvers\OpenSees.exe"
$dllDir = Join-Path $Root "plugins\HardeningSoil\build\windows"
$ucrt = "C:\msys64\ucrt64\bin"
$env:PATH = "$dllDir;$ucrt;$env:PATH"
$log = Join-Path $Ver "logs\oedometer.log"
Push-Location (Join-Path $Root "examples\hs_oedometer")
try {
  & $Py ".\run.py" 2>&1 | Tee-Object -FilePath $log
  if ($LASTEXITCODE -ne 0) { throw "hs_oedometer/run.py exit $LASTEXITCODE" }
} finally { Pop-Location }

$dst = Join-Path $Ver "results\oedometer"
New-Item -ItemType Directory -Force -Path $dst | Out-Null
Copy-Item -Force (Join-Path $Root "examples\hs_oedometer\results\*") $dst -ErrorAction SilentlyContinue
# also docs/hs-oedometer compare if present
$docs = Join-Path $Root "docs\hs-oedometer"
if (Test-Path -LiteralPath $docs) {
  Copy-Item -Force (Join-Path $docs "compare.json") (Join-Path $dst "docs_hs_oedometer_compare.json") -ErrorAction SilentlyContinue
  Copy-Item -Force (Join-Path $docs "theory_vs_fe.md") (Join-Path $dst "docs_hs_oedometer_theory_vs_fe.md") -ErrorAction SilentlyContinue
  Copy-Item -Force (Join-Path $docs "case_AB.png") (Join-Path $Ver "figures\oedometer_case_AB.png") -ErrorAction SilentlyContinue
  Copy-Item -Force (Join-Path $docs "case_D.png") (Join-Path $Ver "figures\oedometer_case_D.png") -ErrorAction SilentlyContinue
}
Get-ChildItem -LiteralPath $dst -Filter *.png -ErrorAction SilentlyContinue | ForEach-Object {
  Copy-Item -Force $_.FullName (Join-Path $Ver "figures\$($_.Name)")
}
Write-Host "Oedometer copied to $dst"
