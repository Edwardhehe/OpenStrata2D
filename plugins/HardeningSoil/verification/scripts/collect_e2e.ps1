# Collect e2e tcl theory outputs already in tests/tcl_theory_e2e
$ErrorActionPreference = "Stop"
$Root = (Resolve-Path (Join-Path $PSScriptRoot "..\..\..\..")).Path
$Ver = Resolve-Path (Join-Path $PSScriptRoot "..")
foreach ($name in @('hs_static','hs_staged')) {
  $src = Join-Path $Root "tests\tcl_theory_e2e\$name"
  $dst = Join-Path $Ver "results\e2e_$name"
  New-Item -ItemType Directory -Force -Path $dst | Out-Null
  if (Test-Path -LiteralPath $src) {
    Copy-Item -Force -Recurse (Join-Path $src "*") $dst
    Write-Host "Copied $src -> $dst"
  } else {
    Write-Host "MISSING $src"
  }
}
