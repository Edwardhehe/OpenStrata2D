# Run all HS verification collectors (local; no git)
$ErrorActionPreference = "Continue"
$here = $PSScriptRoot
& (Join-Path $here 'run_paper_validation.ps1')
& (Join-Path $here 'run_oedometer.ps1')
& (Join-Path $here 'collect_e2e.ps1')
# C# tests optional / longer — still try
& (Join-Path $here 'run_csharp_hs_tests.ps1')
# Extra: HS-Small / psi / OCR / cyclic / FE-CD attempt
& (Join-Path $here 'run_full_extra.ps1')
$root = (Resolve-Path (Join-Path $here "..\..\..\..")).Path
$py = Join-Path $root ".venv\Scripts\python.exe"
$plot = Join-Path $here "plot_verification.py"
if (Test-Path $py) { & $py $plot }
Write-Host "ALL HS verification scripts finished"
