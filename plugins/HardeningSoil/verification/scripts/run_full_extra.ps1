# Extra HS verification: small-strain / psi / OCR / cyclic / FE-CD attempt / N/A notes
$ErrorActionPreference = "Continue"
$here = $PSScriptRoot
$ver = Split-Path $here -Parent
$root = (Resolve-Path (Join-Path $ver "..\..\..")).Path
$py = Join-Path $root ".venv\Scripts\python.exe"
if (-not (Test-Path $py)) { $py = "python" }
$script = Join-Path $ver "drivers\hs_extra_suite.py"
$logDir = Join-Path $ver "logs"
New-Item -ItemType Directory -Force -Path $logDir | Out-Null
$log = Join-Path $logDir "full_extra.log"
Write-Host "Running HS full-extra suite -> $log"
& $py $script 2>&1 | Tee-Object -FilePath $log
Write-Host "full_extra exit=$LASTEXITCODE"
